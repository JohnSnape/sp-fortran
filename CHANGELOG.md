# Changes

## Unreleased

- Whole-array arithmetic: `A = 0`, `A = B`, `C = A * B + 1`, `A = SQRT(B)`, comparisons such as `BIG = A > 2.5`, array constructors `[1, 2, 3]` and `(/ 1, 2, 3 /)`, arrays of any type including CHARACTER and derived types, and whole-array expressions in `PRINT` and `WRITE`. The reductions `SUM`, `PRODUCT`, `MAXVAL`, `MINVAL`, `COUNT`, `ANY`, `ALL` and `DOT_PRODUCT` take an array or an array expression. The arrays in an expression must have the same size (checked when the compiler knows the sizes, at run time otherwise). Not supported: array sections `A(2:4)`, `WHERE`, `FORALL`, `MATMUL` and the other array functions, `DIM=` and `MASK=`, implied DO and CHARACTER items in a constructor, and a reduction of an array expression in `ELSE IF`, `DO WHILE` or a DO's bounds.
- Allocatable arrays: `INTEGER, ALLOCATABLE :: V(:)`, `ALLOCATE(V(N), M(0:2,3), STAT=IERR)`, `DEALLOCATE`, and the functions `ALLOCATED`, `SIZE`, `LBOUND` and `UBOUND` (which also work on ordinary arrays). They can be locals, `SAVE`d, module variables, host variables of an internal procedure, and `ALLOCATABLE` dummy arguments, and they can be passed to an ordinary array dummy. Not supported: allocatable `CHARACTER` and derived-type arrays, allocatable components and function results, `SOURCE=`, `MOLD=`, `ERRMSG=`, `MOVE_ALLOC`, assumed-shape `(:)` dummies, and automatic freeing on return (the garbage collector does it).
- Derived types: `TYPE name ... END TYPE`, variables `TYPE(name) :: x` and arrays of them, components with `%` (nested, with array components and CHARACTER components), default values for components, structure constructors (`POINT(1.0, 2.0)`), assignment of a whole value, derived types as arguments and function results, in modules, and in list-directed `READ` and `PRINT` (a whole value is written component by component). Not supported: `EXTENDS`, type-bound procedures, pointer and allocatable components, array constructors, whole-array assignment of derived-type arrays, and initial values on a derived-type variable.
- Internal procedures: `CONTAINS` in a program, subroutine, function or module procedure, with `SUBROUTINE` and `FUNCTION` after it. They see the host's variables, arrays, character variables and constants, and may call each other and the host's other internal procedures. One level only, as in Fortran.
- Free-form source: files ending `.f90`, `.f95`, `.f03` and `.f08` are read as free form (`--free` for every file; the SDK compiles them too). `!` comments anywhere, `&` continuation (also inside a string), `;` between statements, labels before the statement, no column limit. Also added, because free-form programs use them: `EXIT` and `CYCLE` (with loop names), a bare `DO`, `SELECT CASE`, construct names (`outer: do` ... `end do outer`), `==` and `/=` written without a space, and the intrinsics `TRIM`, `LEN_TRIM` and `ADJUSTL`.
- Fortran 90 modules: `MODULE name ... CONTAINS ... END MODULE`, with variables (initial values allowed), `PARAMETER` constants and module procedures, and `USE module`, `USE module, ONLY: a, b` and `USE module, local => name`. A module can `USE` another and pass its names on. Also accepted: the `::` form of declarations with `PARAMETER`, `DIMENSION`, `SAVE`, `INTENT`, `PUBLIC` and `PRIVATE` (the last two are ignored), initial values (`INTEGER :: N = 0`), `REAL(8)`, `INTEGER(KIND=4)` and `CHARACTER(LEN=20)`. The source must still be fixed form.
- Recursion: `RECURSIVE FUNCTION F(N) RESULT(R)` and `RECURSIVE SUBROUTINE`. A function with a `RESULT` clause can call itself; the program runs on a thread with a 512 MB stack, so recursion 1,000,000 deep works.
- NAMELIST: the `NAMELIST /group/ names` statement, and `READ` and `WRITE` with `(unit, group)` or `NML=group`. Output and input match libf2c; names are matched without regard to case.

- Bit functions: `IAND`, `IOR`, `IEOR`, `NOT`, `ISHFT`, `ISHFTC`, `IBITS`, `IBSET`, `IBCLR` and `BTEST` (INTEGER and INTEGER*8).
- Library routines: `CALL GETENV(name, value)`, `CALL SYSTEM(command)` and `SYSTEM(command)` as a function that returns the exit status, `CALL FLUSH` and `CALL FLUSH(unit)`, `CALL ABORT` (exit code 134), and `TIME()`, seconds since 1970.

## 0.1.0-rc.1 (2026-11-27)

The first release candidate, for testing.

- All of Fortran 77 except NAMELIST, plus the common extensions (DO WHILE, END DO,
  IMPLICIT NONE, INCLUDE, sized types). Output is byte-identical to f2c/libf2c on the NIST FCVS
  suite (190 of 192 programs; f2c can't build the other two).
- `SpFortran.Sdk` MSBuild SDK and the `dotnet new fortran` template.
- Visual Studio 2022/2026 editor extension, with colours and column guides. In the debugger,
  breakpoints, Locals and stepping all work on the Fortran source.
