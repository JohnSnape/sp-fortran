// Splits one line of fixed-form Fortran 77 into colored tokens. No Visual Studio types here,
// so the headless tests can run it.
//
// The card layout:
//   columns 1-5   statement label (or C / c / * / ! in column 1 for a comment line)
//   column 6      continuation mark (anything but blank or 0)
//   columns 7-72  the statement
//   columns 73-80 card sequence numbers, ignored by the compiler
// A tab in the label field (DEC style) means the statement starts after it; a digit 1-9 right
// after that tab marks a continuation line.
using System;
using System.Collections.Generic;

namespace SpFortran.Editor.Core
{
    public enum TokenKind { Label, Continuation, Sequence, Comment, Keyword, Intrinsic, String, Number, Operator, Identifier }

    public struct Token
    {
        public int Start, Length;
        public TokenKind Kind;
        public Token(int start, int length, TokenKind kind) { Start = start; Length = length; Kind = kind; }
        public override string ToString() => Kind + "@" + Start + "+" + Length;
    }

    public static class FortranScanner
    {
        /// <summary>0-based column where the statement field starts (column 7).</summary>
        public const int CodeStart = 6;
        /// <summary>0-based column after the statement field (column 73).</summary>
        public const int CodeEnd = 72;

        static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PROGRAM", "SUBROUTINE", "FUNCTION", "BLOCK", "BLOCKDATA", "DATA", "END", "ENDIF", "ENDDO",
            "ELSE", "ELSEIF", "THEN", "IF", "DO", "WHILE", "CONTINUE", "GO", "GOTO", "TO", "CALL", "RETURN",
            "STOP", "PAUSE", "ASSIGN", "INTEGER", "REAL", "DOUBLE", "PRECISION", "DOUBLEPRECISION", "COMPLEX",
            "LOGICAL", "CHARACTER", "BYTE", "IMPLICIT", "NONE", "DIMENSION", "COMMON", "EQUIVALENCE",
            "PARAMETER", "EXTERNAL", "INTRINSIC", "SAVE", "FORMAT", "READ", "WRITE", "PRINT", "OPEN", "CLOSE",
            "INQUIRE", "REWIND", "BACKSPACE", "ENDFILE", "ENTRY", "INCLUDE", "NAMELIST",
        };

        static readonly HashSet<string> Intrinsics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "INT", "IFIX", "IDINT", "REAL", "FLOAT", "SNGL", "DBLE", "CMPLX", "DCMPLX", "ICHAR", "CHAR",
            "AINT", "DINT", "ANINT", "DNINT", "NINT", "IDNINT", "ABS", "IABS", "DABS", "CABS", "MOD", "AMOD",
            "DMOD", "SIGN", "ISIGN", "DSIGN", "DIM", "IDIM", "DDIM", "DPROD", "MAX", "MAX0", "AMAX1", "DMAX1",
            "AMAX0", "MAX1", "MIN", "MIN0", "AMIN1", "DMIN1", "AMIN0", "MIN1", "LEN", "INDEX", "AIMAG",
            "DIMAG", "CONJG", "DCONJG", "SQRT", "DSQRT", "CSQRT", "EXP", "DEXP", "CEXP", "LOG", "ALOG", "DLOG",
            "CLOG", "LOG10", "ALOG10", "DLOG10", "SIN", "DSIN", "CSIN", "COS", "DCOS", "CCOS", "TAN", "DTAN",
            "ASIN", "DASIN", "ACOS", "DACOS", "ATAN", "DATAN", "ATAN2", "DATAN2", "SINH", "DSINH", "COSH",
            "DCOSH", "TANH", "DTANH", "LGE", "LGT", "LLE", "LLT",
        };

        static readonly string[] DotWords = { "EQ", "NE", "LT", "LE", "GT", "GE", "AND", "OR", "NOT", "EQV", "NEQV", "TRUE", "FALSE" };

        public static List<Token> ScanLine(string text)
        {
            var t = new List<Token>();
            if (text.Length == 0) return t;

            // where the card columns fall in this line (a tab in the label field skips to column 7)
            int codeAt = -1, contAt = -1;
            int tab = text.IndexOf('\t');
            if (tab >= 0 && tab < 6)
            {
                codeAt = tab + 1;
                if (codeAt < text.Length && text[codeAt] >= '1' && text[codeAt] <= '9') { contAt = codeAt; codeAt++; }
            }
            int col0OfCode = codeAt >= 0 ? CodeStart + (contAt >= 0 ? 1 : 0) : CodeStart;
            int endAt = codeAt >= 0 ? codeAt + (CodeEnd - col0OfCode) : CodeEnd;   // char index of column 73
            if (codeAt < 0) codeAt = CodeStart;
            int limit = Math.Min(text.Length, endAt);

            // comment lines
            char c0 = text[0];
            if (c0 == 'C' || c0 == 'c' || c0 == '*' || c0 == '!' || c0 == 'D' || c0 == 'd' || FirstNonBlankIsBang(text, limit))
            {
                t.Add(new Token(0, limit, TokenKind.Comment));
                if (text.Length > endAt) t.Add(new Token(endAt, text.Length - endAt, TokenKind.Sequence));
                return t;
            }

            // label field
            int lfEnd = Math.Min(text.Length, tab >= 0 && tab < 6 ? tab : 5);
            for (int i = 0; i < lfEnd; i++)
                if (!char.IsWhiteSpace(text[i]))
                {
                    int j = i;
                    while (j < lfEnd && !char.IsWhiteSpace(text[j])) j++;
                    t.Add(new Token(i, j - i, TokenKind.Label));
                    i = j;
                }
            // continuation column
            if (contAt >= 0) t.Add(new Token(contAt, 1, TokenKind.Continuation));
            else if (!(tab >= 0 && tab < 6) && text.Length > 5 && text[5] != ' ' && text[5] != '0')
                t.Add(new Token(5, 1, TokenKind.Continuation));

            // the statement
            int p = codeAt;
            while (p < limit)
            {
                char c = text[p];
                if (c == ' ' || c == '\t') { p++; continue; }
                if (c == '!')
                {
                    t.Add(new Token(p, limit - p, TokenKind.Comment));
                    p = limit;
                    break;
                }
                if (c == '\'' || c == '"')
                {
                    int s = p++;
                    while (p < limit)
                    {
                        if (text[p] == c)
                        {
                            if (p + 1 < limit && text[p + 1] == c) { p += 2; continue; }
                            p++;
                            break;
                        }
                        p++;
                    }
                    t.Add(new Token(s, p - s, TokenKind.String));
                    continue;
                }
                if (c == '.' && DotWord(text, p, limit, out int dl))
                {
                    t.Add(new Token(p, dl, TokenKind.Operator));
                    p += dl;
                    continue;
                }
                if (char.IsDigit(c) || c == '.' && p + 1 < limit && char.IsDigit(text[p + 1]))
                {
                    int s = p;
                    while (p < limit && char.IsDigit(text[p])) p++;
                    if (p < limit && text[p] == '.' && !DotWord(text, p, limit, out _)) { p++; while (p < limit && char.IsDigit(text[p])) p++; }
                    if (p + 1 < limit && "EeDdQq".IndexOf(text[p]) >= 0 && (char.IsDigit(text[p + 1]) || (text[p + 1] == '+' || text[p + 1] == '-') && p + 2 < limit && char.IsDigit(text[p + 2])))
                    {
                        p += 2;
                        while (p < limit && char.IsDigit(text[p])) p++;
                    }
                    t.Add(new Token(s, p - s, TokenKind.Number));
                    continue;
                }
                if (char.IsLetter(c))
                {
                    int s = p;
                    while (p < limit && (char.IsLetterOrDigit(text[p]) || text[p] == '_' || text[p] == '$')) p++;
                    string w = text.Substring(s, p - s);
                    int q = p;
                    while (q < limit && text[q] == ' ') q++;
                    bool call = q < limit && text[q] == '(';
                    // REAL(X) is the intrinsic; REAL X is a declaration: only the call form is an intrinsic
                    TokenKind k = call && Intrinsics.Contains(w) ? TokenKind.Intrinsic
                                : Keywords.Contains(w) ? TokenKind.Keyword
                                : TokenKind.Identifier;
                    t.Add(new Token(s, p - s, k));
                    continue;
                }
                if ("+-*/=()<>:,".IndexOf(c) >= 0) t.Add(new Token(p, 1, TokenKind.Operator));
                p++;
            }
            if (text.Length > endAt) t.Add(new Token(endAt, text.Length - endAt, TokenKind.Sequence));
            return t;
        }

        static bool FirstNonBlankIsBang(string text, int limit)
        {
            for (int i = 0; i < limit; i++)
            {
                if (text[i] == ' ' || text[i] == '\t') continue;
                return text[i] == '!' && i != 5;
            }
            return false;
        }

        static bool DotWord(string text, int p, int limit, out int len)
        {
            len = 0;
            foreach (var w in DotWords)
                if (p + w.Length + 1 < limit
                    && string.Compare(text, p + 1, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) == 0
                    && text[p + w.Length + 1] == '.')
                {
                    len = w.Length + 2;
                    return true;
                }
            return false;
        }
    }
}
