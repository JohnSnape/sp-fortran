using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed class CompileError : Exception
    {
        public readonly string File;
        public readonly int Line;
        public CompileError(string file, int line, string msg) : base(msg) { File = file; Line = line; }
    }

    /// <summary>One Fortran statement after continuation lines are joined: the raw text of columns
    /// 7-72 (case and blanks as written), its label, and where it came from.</summary>
    public sealed class RawStmt
    {
        public string File;
        public int Line;
        public int Label = -1;
        public string Text;
    }

    /// <summary>Reads fixed-form Fortran 77 source: comment lines (C, c, *, ! in column 1, blank
    /// lines, D debug lines), labels in columns 1-5, continuation in column 6, statement text in
    /// columns 7-72 (columns 73-80 were for card sequence numbers and are ignored), DEC tab
    /// format (a tab in the label field; tab then 1-9 is a continuation line), and INCLUDE.</summary>
    public static class Source
    {
        public static int LineLength = 72;
        /// <summary>--free: every file is free-form, whatever its extension.</summary>
        public static bool ForceFree;
        /// <summary>Files read as free form (the debugger and error positions need to know).</summary>
        public static readonly HashSet<string> FreeFiles = new(StringComparer.OrdinalIgnoreCase);

        public static bool IsFreeName(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return ForceFree || e == ".f90" || e == ".f95" || e == ".f03" || e == ".f08" || e == ".f18";
        }

        public static List<RawStmt> Read(string path, List<RawStmt> into = null, int depth = 0, bool? free = null)
        {
            into ??= new List<RawStmt>();
            if (depth > 20) throw new CompileError(path, 0, "INCLUDE nested too deeply");
            string full = Path.GetFullPath(path);
            string text = Encoding.Latin1.GetString(File.ReadAllBytes(full));
            var lines = text.Split('\n');
            if (free ?? IsFreeName(path))
            {
                FreeFiles.Add(full);
                return ReadFree(full, lines, into, depth);
            }
            RawStmt cur = null;
            for (int ln = 0; ln < lines.Length; ln++)
            {
                string line = lines[ln].TrimEnd('\r');
                if (line.Length > 0 && line[line.Length - 1] == '\x1a') line = line.TrimEnd('\x1a');
                if (IsComment(line)) continue;
                string label, body;
                bool cont;
                int tab = line.IndexOf('\t');
                if (tab >= 0 && tab < 6)
                {
                    label = line.Substring(0, tab);
                    string rest = line.Substring(tab + 1);
                    if (rest.Length > 0 && rest[0] >= '1' && rest[0] <= '9') { cont = true; body = rest.Substring(1); }
                    else { cont = false; body = rest; }
                    body = Clip(body, LineLength - 6);
                }
                else
                {
                    line = Clip(line, LineLength);
                    label = line.Length > 5 ? line.Substring(0, 5) : line;
                    char c6 = line.Length > 5 ? line[5] : ' ';
                    cont = c6 != ' ' && c6 != '0';
                    body = line.Length > 6 ? line.Substring(6) : "";
                }
                body = body.Replace('\t', ' ');
                if (cont)
                {
                    if (cur == null) throw new CompileError(full, ln + 1, "continuation line with nothing to continue");
                    if (label.Trim().Length > 0) throw new CompileError(full, ln + 1, "a continuation line can't have a label");
                    cur.Text += body;
                    continue;
                }
                Flush(cur, into, depth);
                cur = new RawStmt { File = full, Line = ln + 1, Text = body };
                string lt = label.Trim();
                if (lt.Length > 0)
                {
                    string digits = lt.Replace(" ", "");
                    if (!int.TryParse(digits, out int lab) || lab <= 0 || digits.Length > 5)
                        throw new CompileError(full, ln + 1, "bad statement label '" + lt + "'");
                    cur.Label = lab;
                }
            }
            Flush(cur, into, depth);
            return into;
        }

        /// <summary>Free-form source: no columns, "!" starts a comment anywhere, a trailing "&amp;" continues the
        /// statement (a leading "&amp;" on the next line is dropped), ";" separates statements, and a
        /// label is a number before the statement.</summary>
        static List<RawStmt> ReadFree(string full, string[] lines, List<RawStmt> into, int depth)
        {
            var sb = new StringBuilder();
            int startLn = 0;
            bool pending = false;
            for (int ln = 0; ln < lines.Length; ln++)
            {
                string line = lines[ln].TrimEnd('\r', '\x1a');
                bool q = false; char qc = '\0'; int bang = -1;
                for (int i = 0; i < line.Length; i++)
                {
                    char ch = line[i];
                    if (q) { if (ch == qc) q = false; }
                    else if (ch == '\'' || ch == '"') { q = true; qc = ch; }
                    else if (ch == '!') { bang = i; break; }
                }
                string code = bang >= 0 ? line.Substring(0, bang) : line;
                code = code.Replace('\t', ' ');
                if (code.Trim().Length == 0) continue;     // blank and comment lines, also between continuation lines
                string t = code.TrimEnd();
                bool more = t.EndsWith("&");
                if (more) t = t.Substring(0, t.Length - 1);
                if (pending)
                {
                    string lead = t.TrimStart();
                    sb.Append(lead.StartsWith("&") ? lead.Substring(1) : t);
                }
                else
                {
                    startLn = ln + 1;
                    sb.Clear();
                    sb.Append(t);
                }
                pending = more;
                if (!pending) EmitFree(full, startLn, sb.ToString(), into, depth);
            }
            if (pending) throw new CompileError(full, startLn, "the last line ends with & and nothing follows");
            return into;
        }

        static void EmitFree(string full, int line, string text, List<RawStmt> into, int depth)
        {
            // split at ";" outside quotes
            var parts = new List<string>();
            bool q = false; char qc = '\0'; int from = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (q) { if (ch == qc) q = false; }
                else if (ch == '\'' || ch == '"') { q = true; qc = ch; }
                else if (ch == ';') { parts.Add(text.Substring(from, i - from)); from = i + 1; }
            }
            parts.Add(text.Substring(from));
            bool first = true;
            foreach (var part in parts)
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                int label = -1;
                if (first && char.IsDigit(p[0]))
                {
                    int d = 0;
                    while (d < p.Length && char.IsDigit(p[d])) d++;
                    if (d == p.Length || p[d] == ' ')
                    {
                        if (d > 5 || !int.TryParse(p.Substring(0, d), out label) || label <= 0)
                            throw new CompileError(full, line, "bad statement label '" + p.Substring(0, d) + "'");
                        p = p.Substring(d).Trim();
                    }
                }
                first = false;
                Flush(new RawStmt { File = full, Line = line, Label = label, Text = p }, into, depth, true);
            }
        }

        static string Clip(string s, int n) => s.Length > n ? s.Substring(0, n) : s;

        static bool IsComment(string line)
        {
            if (line.Length == 0) return true;
            char c = line[0];
            if (c == 'C' || c == 'c' || c == '*' || c == '!' || c == 'D' || c == 'd') return true;
            for (int i = 0; i < line.Length && i < LineLength; i++)
            {
                if (line[i] == ' ' || line[i] == '\t' && i < 6) continue;
                // "!" as the first character of the label field area or of the statement is a comment
                return line[i] == '!' && i != 5;
            }
            return true;
        }

        static void Flush(RawStmt s, List<RawStmt> into, int depth, bool? free = null)
        {
            if (s == null) return;
            if (s.Text.Trim().Length == 0 && s.Label < 0) return;
            // INCLUDE 'file'
            string t = s.Text.TrimStart();
            if (t.Length > 7 && string.Compare(t, 0, "INCLUDE", 0, 7, StringComparison.OrdinalIgnoreCase) == 0)
            {
                string r = t.Substring(7).Trim();
                if (r.Length >= 2 && (r[0] == '\'' || r[0] == '"') && r[r.Length - 1] == r[0])
                {
                    string name = r.Substring(1, r.Length - 2);
                    string p = Path.IsPathRooted(name) ? name : Path.Combine(Path.GetDirectoryName(s.File), name);
                    if (!File.Exists(p)) throw new CompileError(s.File, s.Line, "INCLUDE file not found: " + name);
                    Read(p, into, depth + 1, free);
                    return;
                }
            }
            into.Add(s);
        }
    }
}
