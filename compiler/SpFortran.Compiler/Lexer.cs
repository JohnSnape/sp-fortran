using System;
using System.Collections.Generic;
using System.Text;

namespace SpFortran.Compiler
{
    public enum TK { Ident, Int, Real, Str, Op, DotOp, Logical, End }

    public sealed class Tok
    {
        public TK K;
        public string S;       // identifier (upper case), number text, operator, dot-operator name
        public byte[] Bytes;   // character constant
        public bool Hollerith;
        public override string ToString() => K == TK.Str ? "'" + Encoding.Latin1.GetString(Bytes) + "'" : S;
    }

    /// <summary>Statement scanning, Fortran 77 style: blanks don't matter outside character
    /// constants, so the statement is first compressed (constants pulled out, blanks removed,
    /// letters upper-cased) and then classified and tokenized. Hollerith constants (5HHELLO) and
    /// trailing ! comments are handled before compression.</summary>
    public sealed class Scan
    {
        public readonly string C;                 // compressed text; \u0001 + n stands for string n
        public readonly List<byte[]> Strings = new();
        public readonly List<bool> Holl = new();
        public int P;                             // position in C

        public Scan(string raw, bool dataStmt)
        {
            var sb = new StringBuilder();
            int i = 0;
            char prevSig = '\0'; // last significant (non-blank) character emitted
            while (i < raw.Length)
            {
                char c = raw[i];
                if (c == '\'' || c == '"')
                {
                    var bytes = new List<byte>();
                    char q = c;
                    i++;
                    for (; ; )
                    {
                        if (i >= raw.Length) break; // unterminated: take to end of statement
                        if (raw[i] == q)
                        {
                            if (i + 1 < raw.Length && raw[i + 1] == q) { bytes.Add((byte)q); i += 2; continue; }
                            i++;
                            break;
                        }
                        bytes.Add((byte)raw[i]);
                        i++;
                    }
                    AddString(sb, bytes.ToArray(), false);
                    prevSig = '\'';
                    continue;
                }
                if (c == '!')
                    break; // comment to end of line
                if (char.IsDigit(c) && (prevSig == '(' || prevSig == ',' || prevSig == '/' || prevSig == '=' || (prevSig == '*' && dataStmt)))
                {
                    // possible Hollerith nH...
                    int j = i, n = 0;
                    while (j < raw.Length && (char.IsDigit(raw[j]) || raw[j] == ' ')) { if (raw[j] != ' ') n = n * 10 + raw[j] - '0'; j++; }
                    if (j < raw.Length && (raw[j] == 'H' || raw[j] == 'h') && n > 0)
                    {
                        var bytes = new byte[n];
                        int k = 0;
                        j++;
                        for (; k < n; k++, j++) bytes[k] = j < raw.Length ? (byte)raw[j] : (byte)' ';
                        AddString(sb, bytes, true);
                        prevSig = '\'';
                        i = j;
                        continue;
                    }
                }
                if (c == ' ' || c == '\t') { i++; continue; }
                char u = char.ToUpperInvariant(c);
                sb.Append(u);
                prevSig = u;
                i++;
            }
            C = sb.ToString();
        }

        void AddString(StringBuilder sb, byte[] b, bool holl)
        {
            sb.Append('\u0001').Append((char)('Ā' + Strings.Count));
            Strings.Add(b);
            Holl.Add(holl);
        }

        public bool AtEnd => P >= C.Length;
        public char Peek(int k = 0) => P + k < C.Length ? C[P + k] : '\0';
        public string Rest => C.Substring(Math.Min(P, C.Length));

        public bool StartsWith(string kw) => string.CompareOrdinal(C, P, kw, 0, kw.Length) == 0;

        public bool Accept(string kw)
        {
            if (!StartsWith(kw)) return false;
            P += kw.Length;
            return true;
        }

        /// <summary>Index of the parenthesis matching the one at position open, or -1.</summary>
        public int Match(int open)
        {
            int depth = 0;
            for (int i = open; i < C.Length; i++)
            {
                if (C[i] == '\u0001') { i++; continue; }
                if (C[i] == '(') depth++;
                else if (C[i] == ')') { if (--depth == 0) return i; }
            }
            return -1;
        }

        /// <summary>Position of the first top-level (paren depth 0) occurrence of ch from 'from', or -1.</summary>
        public int TopLevel(char ch, int from)
        {
            int depth = 0;
            for (int i = from; i < C.Length; i++)
            {
                char c = C[i];
                if (c == '\u0001') { i++; continue; }
                if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (depth == 0 && c == ch)
                {
                    if (ch == '=' && (i + 1 < C.Length && C[i + 1] == '=' || i > 0 && (C[i - 1] == '=' || C[i - 1] == '<' || C[i - 1] == '>' || C[i - 1] == '/'))) continue;
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Digits only (statement labels, lengths after *).</summary>
        public int Digits()
        {
            int s = P;
            while (P < C.Length && char.IsDigit(C[P])) P++;
            if (P == s) return -1;
            return int.Parse(C.Substring(s, P - s));
        }

        static readonly string[] DotOps = { "EQ", "NE", "LT", "LE", "GT", "GE", "AND", "OR", "NOT", "EQV", "NEQV", "TRUE", "FALSE", "XOR" };

        static bool IsDotOpAt(string c, int p, out string name)
        {
            name = null;
            if (p >= c.Length || c[p] != '.') return false;
            int j = p + 1;
            while (j < c.Length && char.IsLetter(c[j])) j++;
            if (j >= c.Length || c[j] != '.' || j == p + 1) return false;
            string n = c.Substring(p + 1, j - p - 1);
            foreach (var d in DotOps) if (d == n) { name = n; return true; }
            return false;
        }

        /// <summary>The next token.</summary>
        public Tok Next()
        {
            if (P >= C.Length) return new Tok { K = TK.End, S = "" };
            char c = C[P];
            if (c == '\u0001')
            {
                int n = C[P + 1] - 'Ā';
                P += 2;
                return new Tok { K = TK.Str, Bytes = Strings[n], Hollerith = Holl[n] };
            }
            if (char.IsLetter(c) || c == '_' || c == '$')
            {
                int s = P;
                while (P < C.Length && (char.IsLetterOrDigit(C[P]) || C[P] == '_' || C[P] == '$')) P++;
                return new Tok { K = TK.Ident, S = C.Substring(s, P - s) };
            }
            if (char.IsDigit(c) || c == '.' && P + 1 < C.Length && char.IsDigit(C[P + 1]))
            {
                int s = P;
                bool real = false;
                while (P < C.Length && char.IsDigit(C[P])) P++;
                if (P < C.Length && C[P] == '.' && !IsDotOpAt(C, P, out _))
                {
                    real = true;
                    P++;
                    while (P < C.Length && char.IsDigit(C[P])) P++;
                }
                if (P < C.Length && (C[P] == 'E' || C[P] == 'D' || C[P] == 'Q'))
                {
                    int q = P + 1;
                    if (q < C.Length && (C[q] == '+' || C[q] == '-')) q++;
                    if (q < C.Length && char.IsDigit(C[q]))
                    {
                        real = true;
                        P = q;
                        while (P < C.Length && char.IsDigit(C[P])) P++;
                    }
                }
                return new Tok { K = real ? TK.Real : TK.Int, S = C.Substring(s, P - s) };
            }
            if (c == '.' && IsDotOpAt(C, P, out string name))
            {
                P += name.Length + 2;
                if (name == "TRUE" || name == "FALSE") return new Tok { K = TK.Logical, S = name };
                return new Tok { K = TK.DotOp, S = name };
            }
            // operators
            string two = P + 1 < C.Length ? C.Substring(P, 2) : "";
            if (two == "**" || two == "//" || two == "==" || two == "/=" || two == "<=" || two == ">=")
            {
                P += 2;
                return new Tok { K = TK.Op, S = two };
            }
            P++;
            return new Tok { K = TK.Op, S = c.ToString() };
        }

        public Tok PeekTok()
        {
            int s = P;
            var t = Next();
            P = s;
            return t;
        }
    }
}
