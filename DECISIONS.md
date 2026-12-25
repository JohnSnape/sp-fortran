# SP Fortran: decisions log

Every design decision and trade-off, newest last. **User's call** marks decisions the user made;
the rest are engineering calls made during the spikes and can be revisited.

## 2026-11-25: before spike 1

- **User's call:** Fortran 77 is the next language after SP COBOL and SP Basic, for Visual Studio
  2022 (the order Harbour, Fortran, QBasic came from the feasibility checks in
  `D:\CALUDE CODE\language-ports`; QBasic was done first).
- **Name: SP Fortran** (code names `SpFortran.*`), following SP COBOL and SP Basic. Not confirmed
  by the user yet; easy to change before the first GitHub push.
- **Licences** (from `language-ports\fortran\FORTRAN-FEASIBILITY.md`): f2c and libf2c carry the
  AT&T/Lucent/Bellcore permissive notice (MIT-like plus a no-endorsement clause). The runtime
  ports libf2c and keeps that notice in `THIRD-PARTY-NOTICES.md`. Our own code is MIT.

## Spike 1

- **A new C# compiler instead of forking f2c** (the feasibility report proposed changing f2c's C
  output stage). Reasons: SP Basic showed a hand-written C# front end gets to real programs fast;
  f2c's pass 2 works on C-shaped trees (pointers, `*n`, `i__1` temporaries) that would have to be
  un-picked to get typed C# with `ref` parameters; f2c needs MSYS2 gcc in `-std=gnu89` mode to
  build, which users would then need too. One `dotnet` tool is simpler to ship. f2c stays as the
  **test oracle**, and libf2c is still the spec for the runtime.
- **Test oracle: f2c -R -a + gcc + libf2c** (built from netlib in `D:\lp-build`). `-R` keeps
  REAL arithmetic in single precision, as Fortran says (f2c's default promotes it to double).
  `-a` makes local variables automatic, matching our default (below). gcc needs `-fcommon` so
  COMMON blocks in two source files link. Tests compare standard output byte for byte, the exit
  status (zero or not), and any data files listed in `tests\NAME.files`.
- **Output looks like Unix f77 / f2c**: `E` editing prints `.17321E+01` with no leading zero (both
  forms are legal Fortran 77; gfortran prints `0.17321E+01`), list-directed REAL output is
  `%.9G` with a forced decimal point (`-2.5`, `3.`). The FORMAT engine is libf2c's `fmt.c`,
  `wrtfmt.c`, `wref.c` and `rdfmt.c` ported line by line, so every edit descriptor, scale
  factor, reversion rule and `****` overflow matches. A compatibility switch for gfortran or VAX
  style can come later if users ask.
- **Fixed form, columns 7-72.** Columns 73-80 (card sequence numbers) are ignored, as f2c does;
  `--long-lines` lifts the limit. Also accepted: DEC tab format, `!` comments, lower case, `D`
  debug lines as comments, INCLUDE.
- **Blanks don't matter** outside character constants: each statement is compressed (strings
  pulled out, blanks removed, upper-cased) and classified the classic way (a top-level `=` with
  no top-level comma after it is an assignment, so `DO 10 I = 1.5` assigns to `DO10I`).
  Hollerith `nH...` is recognised after `(`, `,`, `/`, `=`, and after `*` in DATA.
- **Structured C# for DO and block IF**, not SP Basic's flat `goto` lowering. Fortran 77 forbids
  jumping into a DO range or an IF block, and C# allows jumps out of blocks and within them, so
  f2c-style structured output is legal C#. A DO's terminal statement (`10 CONTINUE`) sits at the
  end of the innermost loop body that ends there, so `GO TO 10` from inside means "next
  iteration". Old code that jumps *into* a loop or IF block (pre-F77 "extended range") will get
  a C# compile error mapped to the Fortran line; none of the tests needed it.
- **DO loops**: integer variable with step +1/-1 becomes `for (lim = e2, I = e1; I <= lim; I++)`;
  any other step or a REAL variable uses the Fortran 77 trip count, worked out once. The
  variable's value after the loop is what Fortran 77 says.
- **Local variables are automatic** (C# locals, start at zero), except those in SAVE or DATA,
  which become static fields. `--save` makes every local static, like VAX FORTRAN and the old
  Unix f77 did, for programs that rely on values surviving between calls. Main program variables
  are ordinary locals, so the VS Locals window shows them.
- **Names stay Fortran names**, upper-cased (`TABLE`, `ISUM`), so the debugger shows them. Only
  generated helpers start with `__`.
- **Storage model:**
  - Local arrays are plain .NET arrays (`float[] A`), indexed 0-based column-major
    (`A[(I - 1) + (J - 1) * 10]`).
  - COMMON blocks and EQUIVALENCE groups are `byte[]` blocks laid out as Fortran says (members in
    order, **no padding**; f2c's C structs pad for alignment, so mixed-type COMMON could differ
    from f2c in odd cases). Members are views: scalars are `ref` locals
    (`ref int N = ref Storage.At<int>(__c_SHARED, 0)`), arrays are `FArr<T>` over the bytes,
    CHARACTER is `FStr` over the bytes. Each COMMON block is as long as its longest declaration.
  - LOGICAL is `bool` in C# but takes 4 bytes in COMMON/EQUIVALENCE (`FArr` has a stride).
  - Array dummy arguments are `FArr<T>` (an array plus a starting element), so passing `A(K,J)`
    passes the column from that element on (sequence association), as LINPACK-style code
    expects. Adjustable bounds (`A(LDA,*)`) are worked out once at entry.
  - Scalar dummies are `ref` parameters. An expression, a constant, or a variable of another type
    goes through `__F.Tmp()` (a fresh cell), so the callee can't change a constant.
  - CHARACTER values are bytes (Latin-1), `FStr` = (buffer, offset, length). A substring is a view,
    so `LINE(6:9) = 'ABCD'` writes into LINE. `CHARACTER*(*)` dummies take the actual's length.
- **REAL stays single precision**; intrinsic functions on REAL go through the double-precision
  function and round back (`(float)Math.Sin(x)`), which is what the f2c-compiled C does.
  `X**k` for a constant k is multiplied out in f2c's order (`putpower`), other integer powers use
  libf2c's `pow_ri`/`pow_di` (computed in double). This is why the numeric tests match to the
  last bit.
- **Integer overflow wraps** (C# default, as in C). Integer division by zero stops the program
  with "Integer divide by zero."
- **Statement functions are expanded in place** (each dummy replaced by the converted actual),
  because a C# local function can't capture the `ref` locals that COMMON members are.
- **Records end in CR LF** on Windows, for standard output and files, as the C runtime's text mode
  writes them; input accepts CR LF or LF.
- **A last line without a newline is still a record.** libf2c reports end-of-file on that READ
  (even though it read the data) when the file has no final newline; we report it on the next
  READ instead. Files saved by Notepad often end without a newline.
- **Run-time errors** print libf2c's messages ("fmt: read unexpected character / apparent state:
  unit 5 (unnamed) / last format: ...") to standard error, unless ERR=/END=/IOSTAT= is given.
- **Test safety net**: `SPFORTRAN_TIME_LIMIT=seconds` stops a runaway program (exit code 124);
  the test runner sets it to 20. The tools never kill processes.

## Spike 2

- **User's call:** start spike 2 (2026-11-26).
- **Oracle switched to f2c -K + gcc -std=gnu89.** gcc 16 rejects f2c's ANSI prototypes when a
  program passes one array as two types (legal Fortran 77). All spike-1 expected outputs were
  rebuilt and were byte-identical.
- **Hand-checked override for an f2c bug:** with `-R`, an INTRINSIC REAL function passed as an
  argument is passed as the C double-precision function, and the result is garbage
  (`tests\PROCS.f77.out` holds the right answer). Fortran 77 semantics win over f2c, as QB 4.5
  wins over QB64 in SP Basic.
- **Unformatted and direct-access files follow libf2c byte for byte**: 4-byte record lengths
  around each unformatted sequential record; RECL in bytes; formatted direct records padded with
  blanks and no newline; a short direct-access record is end of file reported through ERR=
  (libf2c is built without `Pad_UDread`). With no FORM=, a file opened with RECL= is
  unformatted (libf2c's rule).
- **INQUIRE answers what libf2c answers**, quirks included: an unused unit number "exists" and
  reads as UNFORMATTED, and a unit keeps its FORM/RECL after CLOSE. Values libf2c leaves alone
  (ACCESS of an unconnected unit, RECL of an unknown file) leave the variable alone.
- **I/O status routing copies f2c's generated code** (only ERR= or only END=: any nonzero
  status jumps there; otherwise by sign; IOSTAT= limits jumps to its own sign).
- **Dummy procedures are delegates** typed from use: the first call of the dummy inside the
  subprogram, or the procedure a caller passes, fixes the signature, and the emitter unifies them
  across the program in dry-run passes (up to 6) before the real one. A dummy that is never
  called and only passed on gets the signature of where it goes. Fortran 77 requires EXTERNAL
  (or INTRINSIC) on a procedure name passed as an argument; SP Fortran relies on that.
- **A scalar passed to an array dummy is boxed**: the variable is a `ref` into a one-element
  `FArr` over bytes for its whole life, so the callee writes straight into it (no copy-back
  step) and the debugger still shows it as a plain variable.
- **An array passed as another type becomes byte-backed** (`FArr<T>` over `byte[]`) for its
  whole life, so every routine sees the same bytes, as on the old machines. Arrays that are never
  passed that way stay plain .NET arrays.
- **ENTRY is a master method plus wrappers**, as f2c does it, rather than duplicating the body.

## Spike 3 (FCVS)

- **User's call:** download the NIST FCVS Fortran 77 suite (2026-11-26). netlib no longer has
  it and NIST's page is gone; it came from the GitHub mirror gklimowicz/FCVS (Arnaud Desitter's
  FCVS 2.1 distribution). Kept outside the repo, like SP Basic's QB64 corpus.
- **The FCVS runner repairs one mirror defect**: 40 files have a duplicated `PROGRAM` line; the
  runner drops it from the copy it compiles. The original files are untouched.
- **Backward T/TL on input keeps the record in memory** instead of seeking the file. This
  differs from libf2c on purpose: libf2c's seek fails on pipes and the keyboard, and gives a false
  end of file on files when a character is pushed back. `tests\CORPUS1.f77.out` holds the
  Fortran 77 answer. The runner now treats a hand-checked output as also overriding f2c's exit
  status.
- **ENDFILE on an unconnected unit follows libf2c** (creates an empty `fort.N`, leaves the
  unit unconnected).
- FM909's five self-reported FAILs are kept as they are: they differ from FCVS's sample string
  only in ways its notes permit (no leading zero, E for D), and they match f2c.

## Spike 4 (Visual Studio)

- **User's call:** Visual Studio integration next (2026-11-26).
- **Same shape as SP COBOL**: an MSBuild SDK package (`<Project Sdk="SpFortran.Sdk/0.1.0" />`)
  in a local feed under `%LOCALAPPDATA%\SP Fortran\feed`, a `dotnet new` template, a VSIX, and
  `tools\install.ps1`. The SDK ships the framework-dependent `spfortran.exe` (needs the .NET 9
  runtime, which the .NET 9 SDK the user needs anyway includes), not a self-contained one.
- **All Fortran files in a project are one program**, compiled together into one C# file
  (Program.f first, then by name), because Fortran links subprograms across files.
- **The editor is MEF only** (content type `SPFortran77` for .f/.for/.f77; .inc is left alone
  because other languages use it): colours and column guides, no package, no commands. There
  is no sequence-number editing like SP COBOL's: Fortran columns 73-80 are optional card numbers,
  shown grey and otherwise ignored.
- **Generated code: a Fortran statement is one stepping point**, and its `#line` uses the C# 10
  span form so the debugger highlights the Fortran statement's own columns.
- **The user's VS 2022 suggests upgrading to VS 2026**: both are supported (VSIX range
  [17.0,19.0)), and both pass the in-VS test; VS 2026 Professional 18.0.1 is already installed
  on this PC.

## 2026-11-27: release candidate 0.1.0-rc.1

- **Release candidate posted to GitHub for testers** (the user's call): public repo
  JohnSnape/sp-fortran, a GitHub pre-release with one zip (install.ps1, the two packages, the
  VSIX, a plain-text README). Not published to nuget.org or the Visual Studio Marketplace: the
  installer's local feed is enough to try it, and the package names can still change.
- **Version 0.1.0-rc.1** on both NuGet packages, and the template's project file names that exact
  SDK version, so the final 0.1.0 can't be mixed up with the RC in the NuGet cache. The VSIX stays
  0.1.0, because VSIX versions must be numeric.
- **The dev scripts no longer assume this PC's drives**: build output goes to
  `$env:SPFORTRAN_BUILD` (default `D:\spfortran-build` if present, else `%TEMP%`), and the
  oracle's f2c location is `$F2C_DIR`.
- **Checked before posting**: 13/13 regression tests, FCVS 190/192 identical with 0 diffs, a
  clean install from the zip (template, build, run, an error message), and the in-VS test (13/13)
  in both VS 2022 and VS 2026.

## 2026-12-21: bit functions

- **User's call:** add the missing bit functions. Added the MIL-STD-1753 set (`IAND`, `IOR`, `IEOR`, `NOT`, `ISHFT`, `ISHFTC`, `IBITS`, `IBSET`, `IBCLR`, `BTEST`) as intrinsics. The result has the type of the arguments (INTEGER*8 if either is), and INTEGER*1 and *2 are widened to INTEGER. `ISHFT` is a logical shift and gives 0 when the count is the word size or more. *(Claude's guess)* The f2c-only names `AND`, `OR`, `XOR`, `LSHIFT` and `RSHIFT` were left out, and no f2c comparison was made because f2c is not installed on this PC; results were checked by hand.
- **User's call:** add `GETENV`, `SYSTEM`, `FLUSH`, `ABORT` and `TIME` too. *(Claude's guess)* They follow libU77 and f2c: `SYSTEM` runs the command through `cmd.exe /c` and returns its exit status, as a function or a CALL; `TIME()` is a function giving Unix seconds, not GNU's `CALL TIME(string)`; `ABORT` prints "Fortran abort routine called" and exits with 134, as an aborted Unix program does; `FLUSH` with no argument flushes every unit. Not compared with f2c.

## 2026-12-21: NAMELIST

- **User's call:** add NAMELIST. It follows libf2c's `xwsne.c` (output) and `rsne.c` (input), checked byte for byte against f2c: the new test `tests\NAMELIST.f` writes and reads three groups.
- **Output** is `&GROUP `, one `NAME =` per variable with values written list-directed, `, ` between variables, and `/` at the end. CHARACTER values are quoted with `'` doubled, as `f__Aquote` does.
- **Input** accepts `&GROUP` or `$GROUP`, ends at `/`, `$` or `&` (`$END` works), skips a line of junk before the group and other groups' text with libf2c's "Skipping namelist" message, takes repeat counts, null values, `NAME(i,j)=` element starts, and whole arrays. *(Claude's guess)* Names are matched without regard to case, where libf2c's are case-sensitive: Fortran is not. libf2c's own limits are kept where simpler: no array ranges (`A(1:3)=`, error 123), no substrings, no internal-file NAMELIST (a compile error).
- **How it is generated:** the group's variables are read through the same `__F.R` calls as an ordinary READ, inside a `switch` on the name the runtime found, so no C# lambda has to capture a `ref` local (COMMON members are those). The next name is found by looking ahead for `letters =` or `letters (`; a letter-led value such as `T` is given back to the reader through a small push-back queue.
- **Differences from f2c found in testing, kept:** f2c's error text says "lately reading direct"; ours says "sequential", which is true. `LL=T,F,T D=2.5D0` on one line leaves `D` at 0 in f2c and reads 2.5 here. Uninitialised CHARACTER variables show as NULs in f2c and as blanks here.
- **Correction:** the two entries above say no f2c comparison was made because f2c was not installed. That was wrong: f2c and libf2c are in `D:\lp-build\f2c` and the test runner uses them. The bit functions were then compared with f2c in `tests\BITS.f` (INTEGER only: f2c cannot build INTEGER*8 with this libf2c, and has no `ISHFTC`) and agree. `GETENV`, `SYSTEM`, `FLUSH`, `ABORT` and `TIME` could not be compared: f2c treats `SYSTEM` as a subroutine, and this libf2c lacks the libU77 routines.

## 2026-12-21: recursion

- **User's call:** add recursion support. A subroutine could already call itself, because locals are C# locals (a fresh set per call). Only a function failed (CS0149), because inside `FACT` the name `FACT` is the result variable, so `FACT(N-1)` was an array or call on a variable.
- *(Claude's guess)* Fortran 90's `RESULT(name)` clause is the fix, not a rule that treats `FACT(...)` as a call. It is what the standard says, and it keeps an old F77 program meaning what it meant. `RECURSIVE` is accepted before `FUNCTION`, `SUBROUTINE` or a type, and it changes nothing: the keyword isn't required for a procedure to call itself.
- *(Claude's guess)* The program now runs on a thread with a 512 MB stack, as the default 1 MB gave out near 10,000 calls. The memory is reserved, not used. Infinite recursion still ends in .NET's stack overflow, which can't be caught.
- **Not compared with f2c:** f2c has no `RESULT` clause, so `tests\RECUR.f` has a hand-checked expected output (`RECUR.f77.out`): 10! = 3628800, Fibonacci 1 to 10, 2^10, Ackermann(2,3) = 9, GCD(1071,462) = 21, a countdown, and depth 200,000.

## 2026-12-21: Fortran 90 modules

- **User's call:** add a Fortran 90 module to the compiler. *(Claude's guess)* This means MODULE and USE support, not one particular module. Free-form source is a separate and larger job, so a module is written in fixed form, like the rest.
- *(Claude's guess)* **How it works:** a module is a unit of its own kind (a BLOCKDATA with `IsModule`). Its variables become one COMMON block, `__MOD_name`, and its initial values are DATA for that block, so the existing storage, layout and initialisation code does all the work. Constants stay PARAMETERs. Module procedures are ordinary global procedures, and each gets an implicit `USE` of its module. This keeps the C# output flat and fast, and the debugger sees the variables as they are named.
- **USE** copies constants into the user. For variables it adds the module's whole COMMON block to the user, with imported names under their own (or renamed) names and the rest under hidden `__h_` names, so every user lays the block out the same way. Modules are resolved before their users, whatever the file order, and a circle of modules is an error. `USE` of a module that itself uses another passes those names on.
- *(Claude's guess)* **PUBLIC and PRIVATE are accepted and ignored**: everything in a module is visible. A program that relies on PRIVATE hiding a name still builds, but a name clash it should have avoided is not caught.
- **Not supported:** procedures renamed with `=>`, generic `INTERFACE`, derived types, `MODULE PROCEDURE`, and internal procedures after a program's `CONTAINS`. Procedure names are global, so two modules can't both have a procedure of the same name.
- **Not compared with f2c** (it has no modules): `tests\MODULES.f` has a hand-checked output (`MODULES.f77.out`): a counter, constants, an array, a character variable, re-export through a second module, a module that comes after its user, and `USE ONLY` with a rename.

## 2026-12-21: free-form source

- **User's call:** add free-form source. *(Claude's guess)* Files ending `.f90`, `.f95`, `.f03` or `.f08` are free form and everything else stays fixed form; `--free` forces it for all files. An extension is how every other compiler decides, and it lets a project mix an old `.f` library with new `.f90` code. An `INCLUDE`d file is read in the form of the file that includes it, whatever its extension.
- **How:** only the reader (`Source.cs`) changed. It produces the same statements as the fixed-form reader: it cuts `!` comments (not inside quotes), joins `&` continuations (a leading `&` on the next line is dropped, so a string can continue), splits at `;`, and takes a leading number as the label. The parser, which already ignores blanks, is unchanged. There is no 132-column limit and no check on column 1.
- *(Claude's guess)* **What else went in:** a free-form program is nearly always Fortran 90 in style, so a reader alone would not have built anything. I added what such programs use all the time and the compiler lacked: `EXIT`, `CYCLE` (named too, through C# `goto` labels, unnamed through `break` and `continue`), a bare `DO`, `SELECT CASE`, construct names, the `/=` fix, and `TRIM`, `LEN_TRIM`, `ADJUSTL`. SELECT CASE is built as an IF block whose tests compare the selector, so the selector expression is evaluated once per test, not once; keep it free of side effects.
- **Not supported, and said so:** internal procedures (`CONTAINS` in a program), derived types, `INTERFACE`, allocatable arrays, whole-array arithmetic, `KIND()` as a function, and the rest of Fortran 90. The compiler stops with an error for each of these, rather than guessing.
- **Not compared with f2c** (it reads only fixed form): `tests\FREEFORM.f90` has a hand-checked output (`FREEFORM.f77.out`). `tools\run-tests.ps1` now runs `.f90` tests too.

## 2026-12-21: internal procedures

- **User's call:** add internal procedures. *(Claude's guess)* They are compiled as ordinary procedures, and the host variables they use are passed as extra arguments. C# local functions would be the natural fit, but they can't capture `ref` parameters or `ref` locals, and Fortran dummy arguments, COMMON members and boxed scalars are all `ref`. Extra arguments reuse everything that already works for passing variables (arrays, CHARACTER, boxing, the debugger's Locals), and the output stays flat.
- **How:** `Hosts.cs`. After parsing, each host's internal procedures are examined: a name used in one that it doesn't declare itself, and that the host declares (or uses as a plain variable, so an implicitly typed host variable counts), is host-associated. What a procedure calls among its siblings is added to its list (repeated until nothing changes), and so are the host variables that the bounds of a passed array use. Then every call, in the host and in the siblings, gets those variables added as actual arguments, and the procedure declares them as dummy arguments after its own. Host constants (`PARAMETER`) are copied, not passed.
- *(Claude's guess)* **Statement function trap:** `V(K) = ...` as the first statement of an internal procedure looks like a statement function definition when `V` is a host array, because the procedure doesn't declare it. Those are turned back into assignments once the host is known.
- **Limits:** one level (an internal procedure can't contain another, as in Fortran). Procedure names are global, so two hosts can't each have an internal procedure of the same name. A host variable can't be a dummy procedure or a statement function. Passing an internal procedure as an argument to another procedure, which Fortran 2008 allows, isn't supported when it uses host variables. A local variable that has the same name as a host variable is the local one, as the standard says.
- **Not compared with f2c** (it has none): `tests\INTERNAL.f90` has a hand-checked output (`INTERNAL.f77.out`): host scalars, arrays, a CHARACTER dummy, host dummies with variable bounds, siblings calling siblings, a recursive internal function, an internal procedure inside a module procedure, and a shadowing local.

## 2026-12-21: derived types

- **User's call:** add derived types. *(Claude's guess)* A value of a derived type is a run of bytes with its components one after another and no padding, the same layout the compiler already uses for COMMON blocks, and the runtime type `FRec` (a byte array and an offset) is the C# value. A component is read or written through `Storage.At<T>` at a fixed offset, so `P%X = 1` is a plain C# assignment. This reuses the machinery that COMMON, EQUIVALENCE and the debugger already trust, and it means a type in a module needs nothing new: module variables of a derived type sit in the module's COMMON block.
- **Sharing:** an `FRec` copied into a procedure shares the same bytes, which is what passing by reference means in Fortran. Assignment `A = B` copies the bytes (`CopyFrom`). Arrays of a type are one run of bytes, and element `A(I)` is a view at `(I - lower bound) * size`.
- **Types are global by name**, whichever unit or module they were written in, and are laid out on first use, so a type can be used before the module that defines it in file order. Two types of the same name in different units are an error.
- *(Claude's guess)* **List-directed I/O of a whole value** writes the components in order, as the standard says for list-directed output. Format-directed output (`WRITE(*, '(2F8.2)') P`) works on the same list of components.
- **Default values** (`INTEGER :: N = 3` in the type) are applied when a local variable is created, on every call. They must be constants. A `SAVE`d variable gets them once.
- **Not supported:** `EXTENDS` and type-bound procedures (`CONTAINS` in a type), pointer and allocatable components, array constructors `[...]` (so an array component can't appear in a structure constructor), whole-array assignment `A = B` of arrays of derived type, an initial value on a derived-type variable (`TYPE(P) :: X = P(1,2)`), `EQUIVALENCE` of one, PARAMETER objects, and `NAMELIST` of one. Each stops with a clear error.
- **Not compared with f2c** (it has no derived types): `tests\DERIVED.f90` has a hand-checked output (`DERIVED.f77.out`).

## 2026-12-22: allocatable arrays

- **User's call:** add allocatable arrays. *(Claude's guess)* An allocatable array is an `FAlloc<T>` object (runtime class) holding the .NET array, the lower bound and the extent of each dimension. Element access uses the object's indexer, so the existing subscript code (which already handles bounds known only at run time, as for dummy arrays) works unchanged: it reads `A.Lo[i]` and `A.Ext[i]` where a dummy array reads `__lo_A_1`.
- *(Claude's guess)* It is a class, not a struct, so a procedure that receives it can `ALLOCATE` or `DEALLOCATE` the caller's array, and a module allocatable is one shared static object (`__MODA_<module block>_<name>`) that every user of the module picks up. It converts to an `FArr<T>` where an ordinary array dummy is expected, which is how `CALL S(A, N)` with `A(N)` keeps working.
- **Errors are the Fortran ones:** allocating an allocated array and freeing an unallocated one stop the program with a message, or return 1 in `STAT=` when it is given. Using an unallocated array stops the program ("an array that isn't allocated was used").
- *(Claude's guess)* `SIZE`, `LBOUND` and `UBOUND` also accept ordinary arrays, since a program that uses them on allocatables uses them everywhere. The dimension must be a constant. `LBOUND(A)` without the dimension works for rank 1 only, because arrays as values aren't supported.
- *(Claude's guess)* No automatic freeing at the end of a procedure: the object goes out of scope and the garbage collector takes it. The visible difference is none, since a freed local can't be seen.
- **Not supported:** allocatable `CHARACTER` and derived-type arrays, allocatable components and function results, `SOURCE=`, `MOLD=`, `ERRMSG=`, `MOVE_ALLOC`, assumed-shape `(:)` dummy arguments, whole-array assignment (still the limit it was). Each stops with a clear error.
- **Not compared with f2c** (it has no allocatable arrays): `tests\ALLOCATE.f90` has a hand-checked output.

## 2026-12-22: whole-array arithmetic

- **User's call:** add whole-array arithmetic. *(Claude's guess)* An array assignment or an array expression in `PRINT` becomes one C# `for` loop over the elements. While the expression is turned into code, every whole array in it is written as its element number `__k`, so `C = A * B + 1` is `C[__k] = A[__k] * B[__k] + 1`. The scalar code (type conversion, CHARACTER assignment, derived-type copy) is reused unchanged for each element, which is why arrays of CHARACTER and of derived types work too.
- **Sizes:** all the arrays in an expression must have the same size. The compiler checks it when the sizes are constants (a mismatch is a compile error) and the program checks it when it runs otherwise. Because they have the same size, one linear index serves all of them, whatever their lower bounds or number of dimensions.
- *(Claude's guess)* **Reductions are worked out before the loop.** `A = A - SUM(A) / 5` must use the sum of the old `A`, as Fortran says, so `SUM` and the others are evaluated into a temporary before the statement. An array expression inside a reduction (`SUM(A * A)`) is first worked out into a temporary array, also before the statement. This is why such a reduction can't be in an `ELSE IF` or `DO WHILE` condition or a DO's bounds, which are evaluated at another time than the start of the statement: the compiler says so and asks for a variable. A plain `IF`, a block `IF` and a logical `IF` are fine, and in a logical `IF` the work is done only if the condition is true.
- *(Claude's guess)* **A constructor is copied into a temporary array** before the statement, and the loop reads the temporary, so `A = [A(2), A(1)]` swaps correctly.
- **Reductions** use .NET generic math (`INumber<T>`), so they cover INTEGER and REAL of every size but not COMPLEX. `MAXVAL` of an empty array is the most negative number, as in Fortran.
- **Not supported:** array sections `A(2:4)` and `A(:,1)` (the biggest gap), `WHERE` and `FORALL`, `MATMUL`, `TRANSPOSE`, `RESHAPE`, `MAXLOC` and the other array functions, `DIM=` and `MASK=` on a reduction, implied DO or CHARACTER items in a constructor, assignment to an unallocated allocatable array (it is not allocated for you).
- **Not compared with f2c** (it has no array expressions): `tests\ARRAYS.f90` has a hand-checked output.

## 2026-12-22: array sections

- **User's call:** add array sections. *(Claude's guess)* A section is one more kind of array operand in the loop that whole-array arithmetic already writes. The loop runs over element number `k` of the section, and the section turns `k` back into subscripts of the underlying array: `A(2:10:2)` is element `2 + k * 2`, and for two range dimensions it divides and takes remainders by the extents, first dimension fastest. The ordinary subscript code then makes the address, so lower bounds, allocatable arrays, dummy arrays and every element type work without a case of their own.
- *(Claude's guess)* `A(2:4)` is still read by the parser as a CHARACTER substring, as it always was (a one-subscript range cannot be told apart from a substring until the compiler knows what `A` is). The emitter decides: an array gets a section, a CHARACTER variable gets a substring. Anything with a step or more than one subscript is parsed as a range list right away.
- **Overlap:** `A(2:10) = A(1:9)` must give the old values on the right. When the same array appears on both sides and either is a section, the right side is worked out into a temporary first and then stored. A whole array on both sides (`A = A + 1`) needs no temporary because each element only depends on itself.
- **Arguments:** an array argument is a start address, so only a run of elements next to each other can be passed without copying: a section with one range, step 1, in the first dimension (`A(3:6)`, `M(:,J)`). Passing `M(1,:)` would need copy-in and copy-out, and a silent copy-in only would lose what the procedure stores, so it is an error that says to copy into an array first. An array expression (`A * 2`, `[1, 2, 3]`) is passed as a temporary array, which is safe because it can't be changed.
- **Sizes** are checked as for whole arrays: at compile time when all the bounds are constants, at run time otherwise. An empty section (`A(5:4)`) has size 0 and the loop does nothing.
- **Not supported:** vector subscripts (`A([1,3,2])`), non-consecutive sections as arguments, sections of a component (`P(1:2)%X`), `WHERE` and `FORALL`, `MATMUL`.
- **Not compared with f2c** (it has no sections): `tests\SECTIONS.f90` has a hand-checked output.

## 2026-12-22: WHERE and FORALL

- **User's call:** add WHERE and FORALL. *(Claude's guess)* **WHERE** is the array-assignment loop with a test in it. Every mask expression of the construct is worked out into a LOGICAL temporary array when the construct starts, as the standard asks (an assignment in the body that changes the mask's arrays can't change which elements are chosen). The test for the Nth `ELSEWHERE` is "none of the earlier masks, and this one", and a plain `ELSEWHERE` is "none of them". The test is wrapped around the element assignment, not around the whole right side being worked out, so an element that is masked out is never computed: `WHERE (B /= 0) A = A / B` doesn't divide by zero.
- *(Claude's guess)* **FORALL** is a nest of ordinary loops over the index values with the mask as an `IF` inside, because its body is plain element assignments (`A(I,J) = ...`) and the scalar assignment code does them. The standard says all right sides are worked out before any is stored. That only matters if the statement reads the array it writes, so the compiler checks whether the name on the left appears on the right or in the mask: if not, one loop nest does everything; if so, a first nest stores each right side (and the mask result) in a temporary array and a second nest stores them in the array. A block FORALL is a sequence of such statements sharing the header, which is what the standard means by one statement finishing before the next.
- *(Claude's guess)* **FORALL indices** are saved before and put back after, because their scope is the construct: a FORALL doesn't change a variable called `I` that is used outside. An index that is not declared anywhere is a default INTEGER, even with `IMPLICIT NONE`, as Fortran 2003 says.
- **An array called `WHERE` or `FORALL`** still works: `WHERE(1) = 5` is an assignment because a `=` follows the closing parenthesis.
- **Not supported:** anything but assignments inside `WHERE` and `FORALL` (a nested `WHERE`, `FORALL`, `PRINT` or `CALL` gets a clear error), and either as the statement of a logical `IF` (use a block `IF`).
- **Not compared with f2c** (it has neither): `tests\WHEREALL.f90` has a hand-checked output.

## 2026-12-22: MATMUL

- **User's call:** add MATMUL. *(Claude's guess)* The result is worked out into a temporary array before the statement, the way an array constructor is, so `X = MATMUL(X, X)` is safe and the rest of the expression sees an ordinary array of the right size. It is a plain triple loop in the runtime (`FOps.Matmul`), written with .NET generic math like the reductions, not a call to an optimized library. A program that needs speed on big matrices should use a library.
- *(Claude's guess)* The arguments must be whole arrays of one or two dimensions, not sections or expressions, and both of the same type (no silent conversion; the error says which is which). That keeps the sizes known from the declarations, so a mismatch such as a 2 by 3 matrix times a 2 by 3 matrix is a compile-time error where the sizes are constants. The result is held as a flat array and compared with the left side by its element count, not by its two extents, as every other array expression is.
- **Not supported:** COMPLEX and LOGICAL MATMUL, sections and expressions as arguments, and the other array functions (`TRANSPOSE`, `RESHAPE`, `SPREAD`...). Fortran has them, and each can be added the same way.
- **Not compared with f2c** (it has no MATMUL): `tests\MATMUL.f90` has a hand-checked output.

## 2026-12-22: TRANSPOSE

- **User's call:** add TRANSPOSE. *(Claude's guess)* Built the same way as MATMUL: the transposed array is made into a temporary array before the statement and the expression reads element K of it, so `X = TRANSPOSE(X)` is safe. It works on any numeric or LOGICAL type (COMPLEX too, as nothing is added up), not only the types MATMUL takes.
- *(Claude's guess)* The argument must be a whole two-dimensional array. A section or expression would need its own shape, which the compiler doesn't track (arrays are compared by element count), so it gets a clear error asking for a copy into an array first. That also means `MATMUL(TRANSPOSE(A), B)` isn't accepted yet; assign the transpose to an array.
- **Known gap:** because shapes are compared by element count, assigning a 2 by 3 `TRANSPOSE` result to a 2 by 3 array is not refused though Fortran would. The same is true of every array assignment here.
- **Not compared with f2c** (it has no TRANSPOSE): `tests\TRANSP.f90` has a hand-checked output.

## 2026-12-23: RESHAPE

- **User's call:** add RESHAPE. *(Claude's guess)* The compiler holds an array expression as a flat run of elements and compares arrays by count only, so RESHAPE is a copy of the first N elements of SOURCE (then PAD, used over again) into a temporary array of N = the product of SHAPE. The shape given doesn't change anything else, which is why SHAPE has to be constants: the count must be known when the statement is compiled so it can be checked against the left side.
- *(Claude's guess)* SOURCE may be any array expression (a whole array, a constructor, `Y * 2.0`, `TRANSPOSE(A)`), since it is worked out into a temporary array anyway. Too few elements without a PAD is a compile-time error when the compiler knows the size of SOURCE, otherwise a run-time error.
- **Not supported:** `ORDER=` (the compiler has no keyword arguments in intrinsic calls; the error says "expected ')'"), CHARACTER and derived types, and a SHAPE given as a variable or array name.
- **Not compared with f2c:** `tests\RESHAPE.f90` has a hand-checked output.

## 2026-12-23: SPREAD

- **User's call:** add SPREAD. *(Claude's guess)* Like MATMUL, TRANSPOSE and RESHAPE, the result is made into a temporary array before the statement. DIM has to be a constant because it decides how the elements are laid out, and the layout loop is written for the source's extents, which the compiler takes from the declaration: so a whole array of one or two dimensions works. NCOPIES can be a variable, since it only sets the length of the result (and is checked against the left side at run time then).
- *(Claude's guess)* An array expression as SOURCE (`[5, 6]`, `A(1:3)`, `2 * V`) is treated as a vector of its element count. A section of a two-dimensional array isn't accepted, as its extents aren't tracked; copy it into an array.
- **Not supported:** CHARACTER and derived types, a variable DIM, a SOURCE with more than two dimensions. Each gives a clear error.
- **Not compared with f2c:** `tests\SPREAD.f90` has a hand-checked output.

## 2026-12-23: PACK

- **User's call:** add PACK. *(Claude's guess)* Every earlier array function has a result size the compiler knows when it writes the statement. PACK doesn't: it depends on how many mask elements are true. So the size of the result is kept in a variable (`__pn`), filled in when the temporary array is made, and the statement's loop and size check read the variable. That is the only array function so far whose size is checked only at run time (the message names both sizes), and the only one that the compiler can't check against the left side's declaration.
- *(Claude's guess)* ARRAY and MASK are worked out into temporary arrays the same way SUM's argument is, so both can be expressions (`PACK(X, X > 1.0)`), and a two-dimensional ARRAY and MASK are taken in storage order, as Fortran says. A MASK that is a single value (`PACK(A, .TRUE.)`) isn't supported.
- **Not supported:** CHARACTER and derived types, a scalar MASK, and `SIZE(PACK(...))`, as SIZE takes only a named array here.
- **Not compared with f2c:** `tests\PACK.f90` has a hand-checked output.

## 2026-12-23: UNPACK

- **User's call:** add UNPACK. *(Claude's guess)* The reverse of PACK, built the same way: a temporary array the size of the MASK, made before the statement. Unlike PACK its size is the MASK's, which the compiler can work out, so the result is checked against the left side at compile time when the sizes are constants. Only the number of true mask elements against the length of VECTOR is a run-time check.
- *(Claude's guess)* FIELD is either an array of the MASK's size or one value (the usual way to write it). A single value is passed as a one-element array and a size of -1 tells the runtime to use it everywhere.
- **Not supported:** CHARACTER and derived types, and a scalar MASK.
- **Not compared with f2c:** `tests\UNPACK.f90` has a hand-checked output.

## 2026-12-24: CSHIFT

- **User's call:** add CSHIFT. *(Claude's guess)* Built like the other array functions: a temporary array made before the statement by a runtime call. It takes a named array of any rank, or a vector expression, so the result has the same size as the argument and the compiler can check it against the left side. DIM is a constant and SHIFT is a single value, because there are no keyword arguments yet and an array of shifts would need a different loop. A shift larger than the length wraps round (`CSHIFT(V, 7)` on five elements is `CSHIFT(V, 2)`).
- **Not compared with f2c:** `tests\CSHIFT.f90` has a hand-checked output.

## 2026-12-24: EOSHIFT

- **User's call:** add EOSHIFT. *(Claude's guess)* Shares the argument checking of CSHIFT and differs only in the runtime loop: places shifted in from outside get the boundary value, which is the zero of the type when left out. BOUNDARY must be one value; DIM is the fourth argument and so can only be written after BOUNDARY (no keyword arguments).
- **Not compared with f2c:** `tests\EOSHIFT.f90` has a hand-checked output.

## 2026-12-24: the remaining array functions

- **User's call:** add the remaining array functions. *(Claude's guess)* Which ones: the Fortran 90 array intrinsics still missing were `MAXLOC`, `MINLOC`, `SHAPE`, `MERGE`, `SIZE` of an expression, `DIM=` and `MASK=` on the reductions, and `ORDER=` on `RESHAPE`. Left out as not Fortran 90: `FINDLOC`, `NORM2` and the bit-reduction functions (Fortran 2008).
- *(Claude's guess)* Keyword arguments are read by the parser for the array functions only, and put in the order of the parameters before the compiler sees them, with a `DefaultArg` marker for a skipped one. Other calls still say keywords aren't supported.
- *(Claude's guess)* `MAXLOC(A)` gives an array, as the standard says, so `I = MAXLOC(V)` is an error whose message points to `MAXLOC(V, 1)`.
- *(Claude's guess)* `SUM(A, X)` is told to be a mask rather than a DIM by X being an array. `DIM` must be a constant so the compiler knows the shape of the result.
- **Not compared with f2c:** `tests\ARRFUN.f90` has a hand-checked output.
