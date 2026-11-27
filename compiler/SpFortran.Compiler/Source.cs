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

        public static List<RawStmt> Read(string path, List<RawStmt> into = null, int depth = 0)
        {
            into ??= new List<RawStmt>();
            if (depth > 20) throw new CompileError(path, 0, "INCLUDE nested too deeply");
            string full = Path.GetFullPath(path);
            string text = Encoding.Latin1.GetString(File.ReadAllBytes(full));
            var lines = text.Split('\n');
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

        static void Flush(RawStmt s, List<RawStmt> into, int depth)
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
                    Read(p, into, depth + 1);
                    return;
                }
            }
            into.Add(s);
        }
    }
}
