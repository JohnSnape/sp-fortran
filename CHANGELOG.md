# Changes

## 0.1.0-rc.1 (2026-11-27)

The first release candidate, for testing.

- All of Fortran 77 except NAMELIST, plus the common extensions (DO WHILE, END DO,
  IMPLICIT NONE, INCLUDE, sized types). Output is byte-identical to f2c/libf2c on the NIST FCVS
  suite (190 of 192 programs; f2c can't build the other two).
- `SpFortran.Sdk` MSBuild SDK and the `dotnet new fortran` template.
- Visual Studio 2022/2026 editor extension, with colours and column guides. In the debugger,
  breakpoints, Locals and stepping all work on the Fortran source.
