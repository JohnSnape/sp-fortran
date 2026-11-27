// Headless tests of the editor's scanner (no Visual Studio needed).
//   dotnet run --project editor\SpFortran.Editor.Tests -- [PROJECT-ROOT] [MORE-SOURCE-FOLDERS...]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SpFortran.Editor.Core;

static class Tests
{
    static int pass, fail;

    static void Check(bool ok, string what)
    {
        if (ok) pass++;
        else { fail++; Console.WriteLine("FAIL " + what); }
    }

    static string Text(string line, Token t) => line.Substring(t.Start, t.Length);

    static List<(string text, TokenKind kind)> Scan(string line) =>
        FortranScanner.ScanLine(line).Select(t => (Text(line, t), t.Kind)).ToList();

    static void Expect(string line, params (string text, TokenKind kind)[] want)
    {
        var got = Scan(line);
        foreach (var w in want)
            Check(got.Contains(w), "[" + line + "] should have " + w.kind + " '" + w.text + "'; got " +
                  string.Join(" ", got.Select(g => g.kind + ":'" + g.text + "'")));
    }

    static void ExpectNot(string line, string text)
    {
        var got = Scan(line);
        Check(!got.Any(g => g.text == text && g.kind != TokenKind.Identifier), "[" + line + "] '" + text + "' should not be colored");
    }

    static int Main(string[] args)
    {
        // comment lines
        Expect("C     A COMMENT", ("C     A COMMENT", TokenKind.Comment));
        Expect("*     STAR COMMENT", ("*     STAR COMMENT", TokenKind.Comment));
        Expect("      ! A BANG COMMENT", ("      ! A BANG COMMENT", TokenKind.Comment));
        Expect("c lower case", ("c lower case", TokenKind.Comment));

        // label, continuation, statement, sequence area
        Expect("  100 FORMAT (1X, I5)", ("100", TokenKind.Label), ("FORMAT", TokenKind.Keyword), ("I5", TokenKind.Identifier));
        Expect("     &        -0.000049/", ("&", TokenKind.Continuation), ("0.000049", TokenKind.Number));
        Expect("     1  X + Y", ("1", TokenKind.Continuation));
        ExpectNot("     0  X = 1", "0");
        var seq = "      N = 5".PadRight(72) + "00010001";
        Expect(seq, ("N", TokenKind.Identifier), ("5", TokenKind.Number), ("00010001", TokenKind.Sequence));
        Check(Scan(seq).Count(t => t.kind == TokenKind.Number) == 1, "card sequence number isn't a number token");
        // a comment line's sequence area
        Expect("C     COMMENT".PadRight(72) + "00020001", ("00020001", TokenKind.Sequence));

        // keywords, intrinsics, operators, strings
        Expect("      IF (X .GT. 0.0) THEN", ("IF", TokenKind.Keyword), (".GT.", TokenKind.Operator), ("0.0", TokenKind.Number), ("THEN", TokenKind.Keyword));
        Expect("      Y = SQRT(X) + REAL(I)", ("SQRT", TokenKind.Intrinsic), ("REAL", TokenKind.Intrinsic));
        Expect("      REAL X, Y", ("REAL", TokenKind.Keyword));
        Expect("      WRITE (6, *) 'IT''S', \"Q\"", ("WRITE", TokenKind.Keyword), ("'IT''S'", TokenKind.String), ("\"Q\"", TokenKind.String));
        Expect("      L = .TRUE. .AND. .NOT. M", (".TRUE.", TokenKind.Operator), (".AND.", TokenKind.Operator), (".NOT.", TokenKind.Operator));
        Expect("      IF (1.EQ.N) GO TO 10", ("1", TokenKind.Number), (".EQ.", TokenKind.Operator), ("GO", TokenKind.Keyword), ("TO", TokenKind.Keyword), ("10", TokenKind.Number));
        Expect("      D = 1.5D-3 + 2E10 + .5", ("1.5D-3", TokenKind.Number), ("2E10", TokenKind.Number), (".5", TokenKind.Number));
        Expect("      X = 1 ! trailing comment", ("! trailing comment", TokenKind.Comment));
        Expect("      S = 'NOT ! A COMMENT'", ("'NOT ! A COMMENT'", TokenKind.String));

        // DEC tab format
        Expect("\tX = 1", ("X", TokenKind.Identifier));
        Expect("10\tCONTINUE", ("10", TokenKind.Label), ("CONTINUE", TokenKind.Keyword));
        Expect("\t1 + Y", ("1", TokenKind.Continuation), ("Y", TokenKind.Identifier));

        // every line of real programs: spans in range, in order, never overlapping, and nothing
        // before column 7 except labels and continuation marks
        var folders = new List<string>();
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        folders.Add(Path.Combine(root, "tests"));
        folders.Add(Path.Combine(root, "templates", "fortran-console"));
        folders.AddRange(args.Skip(1));
        int files = 0, lines = 0;
        foreach (var folder in folders.Where(Directory.Exists))
            foreach (var f in Directory.GetFiles(folder).Where(p => p.EndsWith(".f", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".FOR", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".f2")))
            {
                files++;
                foreach (var line in File.ReadAllLines(f))
                {
                    lines++;
                    List<Token> toks;
                    try { toks = FortranScanner.ScanLine(line); }
                    catch (Exception e) { Check(false, f + ": exception on [" + line + "]: " + e.Message); continue; }
                    int end = 0;
                    foreach (var t in toks)
                    {
                        bool ok = t.Start >= end && t.Length > 0 && t.Start + t.Length <= line.Length;
                        bool early = line.IndexOf('\t') < 0 && t.Start < FortranScanner.CodeStart
                                     && t.Kind != TokenKind.Label && t.Kind != TokenKind.Continuation && t.Kind != TokenKind.Comment;
                        if (!ok || early) { Check(false, Path.GetFileName(f) + ": bad token " + t + " in [" + line + "]"); break; }
                        end = t.Start + t.Length;
                    }
                }
            }
        Check(files > 0, "found source files to sweep");
        Console.WriteLine($"swept {lines} lines in {files} files");
        Console.WriteLine($"{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }
}
