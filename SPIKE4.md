# SP Fortran spike 4: Visual Studio

Done 2026-11-26. Goal: write, build, run and debug Fortran 77 in Visual Studio 2022 and 2026,
with nothing but `.f` files in the project. Built on SP COBOL's pieces (SDK, template,
VSIX, the in-VS test), simplified for Fortran.

## What a project looks like

```
dotnet new fortran -o MyProg          (or File > New > Project > "Fortran 77 Console App")
MyProg\MyProg.csproj                  <Project Sdk="SpFortran.Sdk/0.1.0" />
MyProg\Program.f                      the main program (plus any SUBROUTINEs and FUNCTIONs)
MyProg\nuget.config                   where SpFortran.Sdk comes from: %LOCALAPPDATA%\SP Fortran\feed
```

Every `.f`, `.for` and `.f77` file in the folder is part of the program, compiled together;
`.inc` files are INCLUDE files and trigger a rebuild when they change. Options in the project
file: `<FortranSave>true</FortranSave>` (local variables keep their values between calls, as on
VAX) and `<FortranLongLines>true</FortranLongLines>` (statements past column 72). F5 runs it;
breakpoints go in the `.f` file.

## The pieces

| Piece | Where | Built by |
|---|---|---|
| **SpFortran.Sdk** (MSBuild SDK package: Sdk.props/targets, the `FortranCompile` task, `spfortran.exe`, `SpFortran.Runtime.dll`) | `sdk\SpFortran.Sdk` | `tools\package-sdk.ps1` → `dist\feed` and `%LOCALAPPDATA%\SP Fortran\feed` |
| **SpFortran.Templates** (`dotnet new fortran`) | `templates\fortran-console` | `tools\package-templates.ps1` → `dist` |
| **SP Fortran Editor** (VSIX, MEF only) | `editor\SpFortran.Editor` | `tools\build-editor.ps1` → `dist\SpFortran.Editor.vsix` |
| installer | `tools\install.ps1` | puts the SDK in the feed, installs the template, runs the VSIX installer |

- **The compile task** runs `spfortran.exe` on all the Fortran files before the C# compiler.
  Its messages become Error List entries on the Fortran file and line, with a plain-English
  hint for the common mistakes (code before column 7, text past column 72, a missing END, an
  undefined subroutine). It is skipped when nothing has changed.
- **The editor**:
  - colours: comment lines (C, c, *, ! in column 1; D debug lines; `!` comments), keywords,
    intrinsic functions (italic, only when called), strings, numbers and `.EQ.`-style
    operators;
  - card layout: statement labels in bold, the continuation mark in column 6, card sequence
    numbers in columns 73-80 in grey italics (the compiler ignores them);
  - column guides: a light band over columns 1-5 and 73+, a dotted line at column 6, a line where
    statements start (column 7), and a red line after column 72;
  - DEC tab-format lines;
  - every colour is changeable in Tools > Options > Fonts and Colors ("Fortran ...").
- **Debugging improvements** found on the way:
  - **One F10 = one Fortran statement.** An I/O statement becomes several C# statements on one
    line (start, one call per item, end). Only the first is now a stepping point; the rest are
    `#line hidden`.
  - **The yellow highlight covers the Fortran statement.** The generated code uses C# 10's
    `#line (line, col) - (line, col) offset "file"` form, so the highlight runs from the
    statement's first character to its last. Before, the C# statement's columns were laid over
    the Fortran line.

## Verified

- **Headless:** `editor\SpFortran.Editor.Tests` checks the scanner on 45 cases and sweeps 110,442
  lines (every test program, the template, and all 192 FCVS programs) for well-formed tokens.
- **Command line:** a project made by `dotnet new fortran` builds, runs, rebuilds incrementally,
  and reports a syntax error as `Program.f(11): error SF0001: ...` with a hint.
- **Inside Visual Studio**, `editor\vs-test\run-vs-test.ps1 [-Version 18]`. It makes a project
  from the template, opens it in the experimental instance and drives it by DTE automation only
  (no keystrokes or mouse). 13 checks pass in **both Visual Studio 2022 (17.14) and Visual
  Studio 2026 (18.0)**:
  - the project builds;
  - breakpoints in the main program and in a subroutine are hit;
  - the debugger shows `Program.f` at the right line, and the stack frame is the Fortran unit;
  - the Locals window has the Fortran variables with the right values, including a dummy
    argument;
  - a Watch on `TABLE[2]` gives TABLE(3);
  - Step Over moves one Fortran statement at a time.

  The test saves a picture of its own Visual Studio window, stopped at the breakpoint:
  `editor\vs-test\editor-vs18.png` shows the colours, the column guides and the statement
  highlight in VS 2026.

Two things learned for the test script: a MEF-only editor reports `Language = "Plain Text"`
through DTE, so the colours are checked by the picture; and opening a `.csproj` makes an unsaved
solution, so the script closes it without saving before Quit.

## Not done

- Not installed into your own Visual Studio: `tools\install.ps1` does that (it runs Visual
  Studio's VSIX installer, which asks before installing). The tests used the experimental
  instances only.
- Watch expressions use C#'s 0-based `TABLE[2]`, not Fortran's `TABLE(3)`; a Fortran expression
  evaluator for the debugger is a larger project.
- No IntelliSense (completion, go to definition) for Fortran names.
