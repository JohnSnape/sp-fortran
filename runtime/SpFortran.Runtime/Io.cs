using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SpFortran.Runtime
{
    /// <summary>An I/O error with libf2c's number: -1 end of file, 100-131 the F_err table, or an
    /// operating-system error.</summary>
    public sealed class IoErr : Exception
    {
        public readonly int Code;
        public readonly string Where;
        /// <summary>Raised under the ERR= flag (libf2c err(cierr, ...)) rather than END=
        /// (err(ciend, ...)). Usually that follows the sign of Code, but libf2c reports some
        /// end-of-file conditions under ERR=.</summary>
        public readonly bool UseErr;
        public IoErr(int code, string where) : base(where) { Code = code; Where = where; UseErr = code > 0; }
        public IoErr(int code, string where, bool useErr) : base(where) { Code = code; Where = where; UseErr = useErr; }
    }

    /// <summary>A Fortran I/O unit. Formatted sequential files are text: records end in CR LF on
    /// output, and CR LF or LF on input, as the C runtime's text mode does on Windows.</summary>
    internal sealed class Unit
    {
        public int No;
        public string Name;            // file name, null for preconnected 0/5/6
        public Stream S;
        public bool Formatted = true, Direct, Scratch;
        public int Recl;
        public bool Uend;              // end of file seen
        public bool EofPending;        // last record had no newline: report EOF next time
        public bool BlankZero;         // BLANK='ZERO'
        public bool Writing;           // last operation was a write
        public bool IsConsoleIn, IsConsoleOut, AutoFlush;
        readonly Stack<int> push = new();

        public int Getc()
        {
            if (push.Count > 0) return push.Pop();
            int b = S.ReadByte();
            if (b == '\r')
            {
                int n = S.ReadByte();
                if (n == '\n') return '\n';
                if (n >= 0) push.Push(n);
            }
            return b;
        }
        public void Ungetc(int c) { if (c >= 0) push.Push(c); }
        public bool HasPushback => push.Count > 0;
        public int PushbackCount => push.Count;
        public void DropPushback() => push.Clear();

        public void NowReading()
        {
            if (Writing) { S.Flush(); Writing = false; }
        }
        public void NowWriting()
        {
            if (!Writing)
            {
                if (push.Count > 0 && S.CanSeek)
                {
                    S.Seek(-push.Count, SeekOrigin.Current);
                    push.Clear();
                }
                Writing = true;
            }
        }

        /// <summary>Called at CLOSE / REWIND / BACKSPACE / ENDFILE: a sequential file ends at the
        /// last record written.</summary>
        public void TruncateIfWritten()
        {
            if (Writing && S.CanSeek && !Direct) { S.Flush(); S.SetLength(S.Position); }
        }

        public void Write(byte[] b, int n) { S.Write(b, 0, n); }
        public void WriteNewline() { S.WriteByte((byte)'\r'); S.WriteByte((byte)'\n'); if (AutoFlush) S.Flush(); }
    }

    internal static partial class Fio
    {
        internal static readonly Dictionary<int, Unit> units = new();
        internal static Unit curunit;
        internal static bool reading, external, formatted = true, sequential = true, listio;
        static int ioflags, status;

        // external output record
        static byte[] obuf = new byte[512];
        // internal file
        static byte[] icbuf;
        static int icbase, icptr, icend, icirlen, icirnum, icnum;

        internal static void Init()
        {
            if (units.Count > 0) return;
            var err = new Unit { No = 0, S = Console.OpenStandardError(), AutoFlush = true, Writing = true, IsConsoleOut = true };
            var inp = new Unit { No = 5, S = new BufferedStream(Console.OpenStandardInput()), IsConsoleIn = true };
            var outp = new Unit { No = 6, S = new BufferedStream(Console.OpenStandardOutput(), 1 << 16), Writing = true, IsConsoleOut = true };
            units[0] = err; units[5] = inp; units[6] = outp;
        }

        internal static void FlushAll()
        {
            foreach (var u in units.Values)
            {
                try { if (u.Writing) u.S.Flush(); } catch (IOException) { }
            }
        }

        internal static void CloseAll()
        {
            foreach (var u in units.Values)
            {
                try
                {
                    if (u.No == 0 || u.No == 5 || u.No == 6) { u.S.Flush(); continue; }
                    u.TruncateIfWritten();
                    u.S.Dispose();
                    if (u.Scratch && u.Name != null) File.Delete(u.Name);
                }
                catch (IOException) { }
            }
        }

        internal static Unit GetUnit(int n, bool forRead, bool fmt = true)
        {
            Init();
            if (n < 0 || n >= 100) throw new IoErr(101, "startio");
            if (units.TryGetValue(n, out var u)) return u;
            // fk_open: an unopened unit is the file fort.N
            string name = "fort." + n;
            var fs = new FileStream(name, forRead ? FileMode.Open : FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            u = new Unit { No = n, Name = name, S = fs, Formatted = fmt };
            units[n] = u;
            Ghost(u);
            return u;
        }

        // ---------------- character traffic ----------------

        static void PutN(byte c)
        {
            if (external)
            {
                if (recpos >= obuf.Length) Array.Resize(ref obuf, obuf.Length * 2 + recpos);
                obuf[recpos++] = c;
            }
            else
            {
                if (icptr < icend && recpos++ < icirlen) icbuf[icptr++] = c;
            }
        }

        static int GetN()
        {
            if (external && !sequential) return YGetc();
            if (external)
            {
                var u = curunit;
                if (u.Uend) return -1;
                int ch = u.Getc();
                if (ch >= 0 && ch != '\n') { recpos++; recHist.Add((byte)ch); return ch; }
                if (ch == '\n') { u.Ungetc(ch); return ch; }
                // end of file in the middle of a record: treat as the end of the record, and
                // report end of file on the next read (libf2c reports it at once)
                if (recpos > 0) { u.EofPending = true; u.Ungetc('\n'); return '\n'; }
                u.Uend = true;
                return -1;
            }
            if (recpos++ < icirlen)
            {
                if (icptr >= icend) return -1;
                return icbuf[icptr++];
            }
            return '\n';
        }

        /// <summary>Characters of the current input record read so far, so T and TL can move
        /// back even on the keyboard or a pipe (libf2c seeks the file instead).</summary>
        static readonly List<byte> recHist = new();

        static void BackUp(int n)
        {
            if (!external) { icptr += n; return; }
            var u = curunit;
            if (sequential)
            {
                int k = Math.Min(-n, recHist.Count);
                for (int i = recHist.Count - 1; i >= recHist.Count - k; i--) u.Ungetc(recHist[i]);
                recHist.RemoveRange(recHist.Count - k, k);
                return;
            }
            if (!u.S.CanSeek || u.HasPushback && n != 0) throw new IoErr(106, "fmt");
            u.S.Seek(n, SeekOrigin.Current);
        }

        /// <summary>f__putbuf: write the record so far (and a newline unless c == 0).</summary>
        static void PutBuf(bool newline)
        {
            if (hiwater > recpos) recpos = hiwater;
            curunit.Write(obuf, recpos);
            if (newline) curunit.WriteNewline();
        }

        // xrd_SL: skip the rest of the input record
        static int XrdSL()
        {
            var u = curunit;
            if (!u.Uend)
            {
                int ch, n = 0;
                while ((ch = u.Getc()) != '\n')
                {
                    if (ch < 0)
                    {
                        // a last record without a newline is still a record
                        if (n > 0 || recpos > 0) u.EofPending = true; else u.Uend = true;
                        break;
                    }
                    n++;
                }
            }
            cursor = recpos = 0;
            recHist.Clear();
            return 1;
        }

        static int DoNewRec()
        {
            if (external && !sequential)
            {
                if (reading) throw new IoErr(110, "dfe");
                YRev();
                hiwater = cursor = 0;
                return 1;
            }
            if (external)
            {
                if (reading) return XrdSL();
                PutBuf(true);
                hiwater = recpos = cursor = 0;
                return 1;
            }
            if (reading)
            {
                // z_rnew
                icptr = icbase + (++icnum) * icirlen;
                recpos = cursor = hiwater = 0;
                return 1;
            }
            // z_wnew
            if (recpos < hiwater) { icptr += hiwater - recpos; recpos = hiwater; }
            while (recpos++ < icirlen && icptr < icend) icbuf[icptr++] = (byte)' ';
            recpos = cursor = hiwater = 0;
            icnum++;
            icptr = icbase + icnum * icirlen;
            return 1;
        }

        static int DoEnd()
        {
            if (external && !sequential)
            {
                if (reading) YRsk(); else YRev();
                return 0;
            }
            if (external)
            {
                if (reading)
                {
                    // x_endp
                    XrdSL();
                    return curunit.Uend ? -1 : 0;
                }
                // xw_end
                if (nonl) { PutBuf(false); curunit.S.Flush(); }
                else PutBuf(true);
                hiwater = recpos = cursor = 0;
                return 0;
            }
            DoNewRec(); // z_endp
            return 0;
        }

        static int DoRevert()
        {
            if (external && !sequential) throw new IoErr(110, "dfe");
            if (external)
            {
                if (reading) { XrdSL(); return 0; }
                if (workdone) { PutBuf(true); workdone = false; }
                hiwater = recpos = cursor = 0;
                return 0;
            }
            if (reading) { DoNewRec(); return 0; }
            if (workdone) DoNewRec();
            hiwater = recpos = cursor = 0;
            workdone = false;
            return 0;
        }

        // ---------------- statement starts ----------------

        static void Begin(int flags)
        {
            Init();
            ioflags = flags;
            status = 0;
        }

        internal static void StartExternal(int unit, string fmt, bool read, bool list)
        {
            reading = read; external = true; formatted = true; sequential = true; listio = list;
            var u = curunit = GetUnit(unit, read, true);
            if (!u.Formatted) throw new IoErr(102, list ? "lio" : "sfe");
            if (u.Direct) throw new IoErr(105, "sfe");
            if (read)
            {
                u.NowReading();
                if (u.IsConsoleIn) FlushAll();
                if (u.EofPending) { u.EofPending = false; u.Uend = true; }
                if (u.Uend) throw new IoErr(-1, "read start");
            }
            else u.NowWriting();
            hiwater = cursor = recpos = 0;
            recHist.Clear();
            nonl = false;
            scale = 0;
            cplus = false;
            cblank = u.BlankZero;
            if (list)
            {
                fmtbuf = "list io";
                lcount = 0; lquit = false; leof = false;
            }
            else
            {
                ParsF(fmt);
                FmtBg();
            }
        }

        internal static void StartInternal(byte[] buf, int off, int reclen, int nrec, string fmt, bool read)
        {
            reading = read; external = false; formatted = true; sequential = true; listio = false;
            curunit = null;
            ParsF(fmt);
            FmtBg();
            cblank = cplus = false; scale = 0;
            icbuf = buf; icbase = icptr = off; icirlen = reclen; icirnum = nrec;
            icend = off + reclen * nrec;
            icnum = recpos = cursor = hiwater = 0;
        }

        /// <summary>List-directed READ / WRITE on an internal file (an f2c extension).</summary>
        internal static void StartInternalList(byte[] buf, int off, int reclen, int nrec, bool read)
        {
            reading = read; external = false; formatted = true; sequential = true; listio = true;
            curunit = null;
            fmtbuf = "list io";
            icbuf = buf; icbase = icptr = off; icirlen = reclen; icirnum = nrec;
            icend = off + reclen * nrec;
            icnum = recpos = cursor = hiwater = 0;
            lcount = 0; lquit = false; leof = false;
        }

        // ---------------- items ----------------

        internal static void Item(ref Val v)
        {
            if (status != 0) return;
            try
            {
                if (!formatted) UnfItem(ref v);
                else if (listio)
                {
                    if (reading) LRead(ref v); else LWrite(ref v);
                }
                else DoFio(ref v, false);
            }
            catch (IoErr e) { Fail(e); }
        }

        internal static void ItemComplex(double re, double im, bool dbl)
        {
            if (status != 0) return;
            if (listio && formatted && !reading)
            {
                try { LwrtC(re, im); } catch (IoErr e) { Fail(e); }
                return;
            }
            var a = new Val { K = dbl ? VK.R8 : VK.R4, D = re };
            Item(ref a);
            var b = new Val { K = dbl ? VK.R8 : VK.R4, D = im };
            Item(ref b);
        }

        internal static int End()
        {
            if (status == 0)
            {
                try
                {
                    int n;
                    if (!formatted) n = UnfEnd();
                    else if (listio)
                    {
                        if (reading) n = ERsle();
                        else if (!external) { while (recpos < icirlen) PutN((byte)' '); n = 0; }
                        else { PutBuf(true); recpos = 0; n = 0; }
                    }
                    else
                    {
                        var dummy = new Val();
                        n = DoFio(ref dummy, true);
                    }
                    // the value e_rsfe() and friends return: f2c's code jumps on it when any of
                    // ERR=, END=, IOSTAT= is given
                    if (n != 0 && ioflags != 0) status = n;
                }
                catch (IoErr e) { Fail(e); }
            }
            if (external && curunit != null && curunit.IsConsoleOut && curunit.No == 0) curunit.S.Flush();
            int r = status;
            status = 0;
            return r;
        }

        static void Fail(IoErr e)
        {
            // cierr is set by ERR= or IOSTAT=, ciend by END= or IOSTAT=
            bool handled = e.UseErr ? (ioflags & 5) != 0 : (ioflags & 6) != 0;
            if (handled) { status = e.Code; return; }
            Fatal(e.Code, e.Where);
        }

        internal static readonly string[] Ferr =
        {
            "error in format", "illegal unit number", "formatted io not allowed", "unformatted io not allowed",
            "direct io not allowed", "sequential io not allowed", "can't backspace file", "null file name",
            "can't stat file", "unit not connected", "off end of record", "truncation failed in endfile",
            "incomprehensible list input", "out of free space", "unit not connected", "read unexpected character",
            "bad logical input field", "bad variable type", "bad namelist name", "variable not in namelist",
            "no end record", "variable count incorrect", "subscript for scalar variable", "invalid array section",
            "substring out of bounds", "subscript out of bounds", "can't read file", "can't write file",
            "'new' file exists", "can't append to file", "non-positive record number", "nmLbuf overflow",
        };

        /// <summary>f__fatal: report an I/O error the way libf2c does, then stop the program.</summary>
        internal static void Fatal(int n, string s)
        {
            var sb = new StringBuilder();
            if (n == -1) sb.Append(s).Append(": end of file\n");
            else if (n >= 100 && n < 100 + Ferr.Length) sb.Append(s).Append(": ").Append(Ferr[n - 100]).Append('\n');
            else sb.Append(s).Append(": error ").Append(n).Append('\n');
            if (curunit != null)
                sb.Append("apparent state: unit ").Append(curunit.No).Append(' ')
                  .Append(curunit.Name != null ? "named " + curunit.Name : "(unnamed)").Append('\n');
            else sb.Append("apparent state: internal I/O\n");
            if (fmtbuf != null) sb.Append("last format: ").Append(fmtbuf).Append('\n');
            sb.Append("lately ").Append(reading ? "reading" : "writing").Append(' ')
              .Append(sequential ? "sequential" : "direct").Append(' ')
              .Append(formatted ? "formatted" : "unformatted").Append(' ')
              .Append(external ? "external" : "internal").Append(" IO");
            status = 0;
            throw new FortranError(sb.ToString(), 1);
        }

        // ================= list-directed output (lwrite.c) =================
        const int LINE = 80, LLOGW = 2;

        static int Llen => external ? LINE : icirlen;

        static void LDoneWrec() { if (recpos != 0) DoNewRec(); }

        static void LwrtI(long n)
        {
            string p = Icvt(n, out int sign, 10);
            if (recpos + p.Length >= Llen) LDoneWrec();
            PutN((byte)' ');
            if (sign != 0) PutN((byte)'-');
            PutStr(p);
        }

        static void LwrtL(long n)
        {
            if (recpos + LLOGW >= Llen) LDoneWrec();
            WrtL(n, LLOGW);
        }

        internal static bool aquote;   // namelist output: quote CHARACTER values (libf2c f__Aquote)

        static void LwrtA(FStr s)
        {
            int len = s.Len, pe = len, a = 0;
            if (aquote)
            {
                a = 3;
                if (len > 1 && s[len - 1] == ' ')
                {
                    while (--len > 1 && s[len - 1] == ' ') { }
                    pe = len;
                }
                for (int i = 0; i < pe; i++) if (s[i] == '\'') a++;
            }
            if (recpos + len + a >= Llen) LDoneWrec();
            if (a != 0 || recpos == 0) PutN((byte)' ');
            if (a != 0)
            {
                PutN((byte)'\'');
                for (int i = 0; i < pe; i++)
                {
                    if (s[i] == '\'') PutN((byte)'\'');
                    PutN(s[i]);
                }
                PutN((byte)'\'');
            }
            else for (int i = 0; i < len; i++) PutN(s[i]);
        }

        /// <summary>l_g: list-directed REAL: blank, sign or blank, then %.9G with a decimal point.</summary>
        internal static string LG(double n)
        {
            var b = new StringBuilder();
            b.Append(' ');
            if (n < 0) { b.Append('-'); n = -n; }
            else b.Append(' ');
            if (n == 0)
            {
                b.Append("0.");
                return b.ToString();
            }
            string g = PrintfG(n, 9);
            if (g[0] == '0') g = g.Substring(1);
            else if (char.IsDigit(g[0]))
            {
                // Fortran 77 insists on having a decimal point
                if (g.IndexOf('.') < 0)
                {
                    int e = g.IndexOf('E');
                    g = e < 0 ? g + "." : g.Substring(0, e) + "." + g.Substring(e);
                }
            }
            b.Append(g);
            return b.ToString();
        }

        /// <summary>printf("%.*G", p, x) for x &gt; 0.</summary>
        internal static string PrintfG(double x, int p)
        {
            if (double.IsNaN(x)) return "NAN";
            if (double.IsInfinity(x)) return "INF";
            string r = x.ToString("E" + (p - 1), CultureInfo.InvariantCulture);
            int ei = r.IndexOf('E');
            int X = int.Parse(r.Substring(ei + 1), CultureInfo.InvariantCulture);
            if (X < -4 || X >= p)
            {
                string m = r.Substring(0, ei);
                if (m.IndexOf('.') >= 0) m = m.TrimEnd('0').TrimEnd('.');
                return m + "E" + (X < 0 ? "-" : "+") + Math.Abs(X).ToString("00", CultureInfo.InvariantCulture);
            }
            string f = x.ToString("F" + (p - 1 - X), CultureInfo.InvariantCulture);
            if (f.IndexOf('.') >= 0) f = f.TrimEnd('0').TrimEnd('.');
            return f;
        }

        static void LwrtF(double n)
        {
            string buf = LG(n);
            if (recpos + buf.Length >= Llen) LDoneWrec();
            PutStr(buf);
        }

        static void LwrtC(double a, double b)
        {
            string ba = LG(a).TrimStart(' ');
            string bb = LG(b).TrimStart(' ');
            int al = ba.Length, bl = bb.Length + 1;
            if (recpos + al + bl + 3 >= Llen) LDoneWrec();
            PutN((byte)' ');
            PutN((byte)'(');
            PutStr(ba);
            PutN((byte)',');
            if (recpos + bl >= Llen)
            {
                DoNewRec();
                PutN((byte)' ');
            }
            PutStr(bb);
            PutN((byte)')');
        }

        static void LWrite(ref Val v)
        {
            switch (v.K)
            {
                case VK.I1: case VK.I2: case VK.I4: case VK.I8: LwrtI(v.I); break;
                case VK.R4: case VK.R8: LwrtF(v.D); break;
                case VK.L1: case VK.L2: case VK.L4: LwrtL(v.I); break;
                case VK.Ch: LwrtA(v.S); break;
            }
        }

        // ================= list-directed input (lread.c) =================
        static int lcount;
        static bool lquit, leof;
        static int ltype; // 0 none, 1 number/logical, 2 char
        static double lx, ly;
        static byte[] lchar;

        static int LGetc()
        {
            if (!external)
            {
                // i_getc (rsli.c)
                if (recpos >= icirlen)
                {
                    if (recpos++ == icirlen) return '\n';
                    icptr = icbase + (++icnum) * icirlen;
                    recpos = cursor = hiwater = 0;
                }
                recpos++;
                if (icptr >= icend) return -1;
                return icbuf[icptr++];
            }
            if (pushq.Count > 0) return pushq.Dequeue();
            var u = curunit;
            if (u.Uend) return -1;
            int ch = u.Getc();
            if (ch >= 0) return ch;
            u.Uend = leof = true;
            return -1;
        }
        static void LUngetc(int c)
        {
            if (!external)
            {
                // i_ungetc
                if (c < 0) return;
                if (--recpos == icirlen) return;
                if (recpos < -1) throw new IoErr(110, "recend");
                icptr--;
                return;
            }
            if (pushq.Count > 0)
            {
                var rest = pushq.ToArray(); pushq.Clear();
                pushq.Enqueue(c);
                foreach (var r in rest) pushq.Enqueue(r);
                return;
            }
            curunit.Ungetc(c);
        }
        static readonly Queue<int> pushq = new();

        static int ERsle()
        {
            if (!external) return 0;
            var u = curunit;
            if (u.Uend) return 0;
            int ch;
            while ((ch = LGetc()) != '\n')
                if (ch < 0)
                {
                    // libf2c reports end of file here even when the items were read from a last
                    // line without a newline; we report it on the next READ instead
                    u.Uend = leof = true;
                    return 0;
                }
            return 0;
        }

        static bool IsBlnk(int c) => c == ' ' || c == '\t';
        static bool IsSep(int c) => c == ' ' || c == ',' || c == '/' || c == '\n';
        static bool IsExp(int c) => c == 'e' || c == 'E' || c == 'd' || c == 'D' || c == 'q' || c == 'Q';
        static bool IsWhit(int c) => c == ' ' || c == '\t' || c == '\n';

        static void LR(bool poststar, bool reqint)
        {
            var s = new StringBuilder();
            int ch, se;
            long e, exp;
            int havenum;
            bool havestar = false, neg;
            if (!poststar)
            {
                if (lcount > 0) return;
                lcount = 1;
            }
            ltype = 0;
            exp = 0;
        retry:
            s.Clear();
            neg = false;
            havenum = 0;
            ch = LGetc();
            if (ch == '-' || ch == '+') { neg = ch == '-'; ch = LGetc(); }
            while (ch == '0') { ++havenum; ch = LGetc(); }
            while (IsDigit(ch))
            {
                if (s.Length < FMAX) s.Append((char)ch); else ++exp;
                ch = LGetc();
            }
            if (ch == '*' && !poststar)
            {
                if (s.Length == 0 || exp != 0 || neg) throw new IoErr(112, "bad repetition count");
                poststar = havestar = true;
                lcount = int.Parse(s.ToString(), CultureInfo.InvariantCulture);
                goto retry;
            }
            if (ch == '.')
            {
                if (reqint) throw new IoErr(115, "invalid integer");
                ch = LGetc();
                if (s.Length == 0)
                    while (ch == '0') { ++havenum; --exp; ch = LGetc(); }
                while (IsDigit(ch))
                {
                    if (s.Length < FMAX) { s.Append((char)ch); --exp; }
                    ch = LGetc();
                }
            }
            havenum += s.Length;
            se = 0;
            bool doExp = false, haveSign = false;
            if (ch == '-' || ch == '+') { doExp = true; haveSign = true; }
            else if (havenum != 0 && IsExp(ch))
            {
                if (reqint) throw new IoErr(115, "invalid integer");
                ch = LGetc();
                doExp = true;
                haveSign = ch == '-' || ch == '+';
            }
            if (doExp)
            {
                if (haveSign)
                {
                    if (ch == '-') se = 1;
                    ch = LGetc();
                }
                if (!IsDigit(ch)) throw new IoErr(112, "exponent field");
                e = ch - '0';
                while (IsDigit(ch = LGetc()))
                {
                    e = 10 * e + ch - '0';
                    if (e > EXPMAX) throw new IoErr(112, "exponent field");
                }
                if (se != 0) exp -= e; else exp += e;
            }
            LUngetc(ch);
            if (s.Length > 0)
            {
                ++havenum;
                int k = s.Length;
                while (s[k - 1] == '0') { --k; ++exp; }
                s.Length = k;
                string num = s.ToString() + (exp != 0 ? "e" + exp.ToString(CultureInfo.InvariantCulture) : "");
                lx = double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (neg) lx = -lx;
            }
            else lx = 0.0;
            if (havenum != 0) ltype = 1;
            else
            {
                switch (ch)
                {
                    case ',': case '/': break;
                    default:
                        if (havestar && (ch == ' ' || ch == '\t' || ch == '\n')) break;
                        throw new IoErr(112, "invalid number");
                }
            }
        }

        static bool RdCount(int ch)
        {
            if (ch < '0' || ch > '9') return true;
            lcount = ch - '0';
            while ((ch = LGetc()) >= '0' && ch <= '9') lcount = 10 * lcount + ch - '0';
            LUngetc(ch);
            return lcount <= 0;
        }

        static void LC()
        {
            int ch;
            if (lcount > 0) return;
            ltype = 0;
            ch = LGetc();
            if (ch != '(')
            {
                if (RdCount(ch))
                {
                    if (!leof) throw new IoErr(112, "complex format");
                    throw new IoErr(-1, "lread", true);
                }
                if (LGetc() != '*')
                {
                    if (!leof) throw new IoErr(112, "no star");
                    throw new IoErr(-1, "lread", true);
                }
                if ((ch = LGetc()) != '(') { LUngetc(ch); return; }
            }
            else lcount = 1;
            while (IsWhit(ch = LGetc())) { }
            LUngetc(ch);
            LR(true, false);
            if (ltype == 0) throw new IoErr(112, "no real part");
            double lz = lx;
            while (IsWhit(ch = LGetc())) { }
            if (ch != ',') { LUngetc(ch); throw new IoErr(112, "no comma"); }
            while (IsWhit(ch = LGetc())) { }
            LUngetc(ch);
            LR(true, false);
            if (ltype == 0) throw new IoErr(112, "no imaginary part");
            while (IsWhit(ch = LGetc())) { }
            if (ch != ')') throw new IoErr(112, "no )");
            ly = lx;
            lx = lz;
        }

        static void LL()
        {
            int ch;
            if (lcount > 0) return;
            lcount = 1;
            ltype = 0;
            ch = LGetc();
            if (IsDigit(ch))
            {
                RdCount(ch);
                if (LGetc() != '*')
                {
                    if (!leof) throw new IoErr(112, "no star");
                    throw new IoErr(-1, "lread", true);
                }
                ch = LGetc();
            }
            if (ch == '.') ch = LGetc();
            switch (ch)
            {
                case 't': case 'T': lx = 1; break;
                case 'f': case 'F': lx = 0; break;
                default:
                    if (IsBlnk(ch) || IsSep(ch) || ch < 0) { LUngetc(ch); return; }
                    throw new IoErr(112, "logical");
            }
            ltype = 1;
            while (!IsSep(ch = LGetc()) && ch >= 0) { }
            LUngetc(ch);
        }

        static void LCHAR()
        {
            int ch;
            if (lcount > 0) return;
            ltype = 0;
            var p = new List<byte>();
            ch = LGetc();
            if (IsDigit(ch))
            {
                // allow Fortran 8x-style unquoted string: either a repetition count or the string
                lcount = ch - '0';
                p.Add((byte)ch);
                for (; ; )
                {
                    ch = LGetc();
                    if (ch == '*')
                    {
                        if (lcount == 0) { lcount = 1; goto noquote; }
                        p.Clear();
                        goto have_lcount;
                    }
                    if (ch == ',' || ch == ' ' || ch == '\t' || ch == '\n' || ch == '/' || ch < 0)
                    {
                        if (ch >= 0) LUngetc(ch);
                        lcount = 1;
                        ltype = 2;
                        lchar = p.ToArray();
                        return;
                    }
                    if (!IsDigit(ch)) { lcount = 1; goto noquote; }
                    p.Add((byte)ch);
                    lcount = 10 * lcount + ch - '0';
                }
            }
            else LUngetc(ch);
        have_lcount:
            int quote;
            ch = LGetc();
            if (ch == '\'' || ch == '"') quote = ch;
            else if (IsBlnk(ch) || (IsSep(ch) && ch != '\n') || ch < 0)
            {
                LUngetc(ch);
                return;
            }
            else
            {
                // Fortran 8x-style unquoted string
                for (; ; )
                {
                    p.Add((byte)ch);
                    ch = LGetc();
                    if (ch == ',' || ch == ' ' || ch == '\t' || ch == '\n' || ch == '/' || ch < 0)
                    {
                        if (ch >= 0) LUngetc(ch);
                        ltype = 2;
                        lchar = p.ToArray();
                        return;
                    }
                }
            }
            ltype = 2;
            for (; ; )
            {
                while ((ch = LGetc()) != quote && ch != '\n' && ch >= 0) p.Add((byte)ch);
                if (ch < 0) throw new IoErr(-1, "lread");
                if (ch == '\n')
                {
                    // a quoted string may run on to the next line; "\" newline drops the backslash
                    if (p.Count > 0 && p[p.Count - 1] == '\\') { p.RemoveAt(p.Count - 1); p.Add((byte)'\n'); }
                    continue;
                }
                if ((ch = LGetc()) == quote) { p.Add((byte)ch); continue; }
                LUngetc(ch);
                lchar = p.ToArray();
                return;
            }
        noquote:
            for (; ; )
            {
                p.Add((byte)ch);
                ch = LGetc();
                if (ch == ',' || ch == ' ' || ch == '\t' || ch == '\n' || ch == '/' || ch < 0)
                {
                    if (ch >= 0) LUngetc(ch);
                    ltype = 2;
                    lchar = p.ToArray();
                    return;
                }
            }
        }

        static void LRead(ref Val v)
        {
            int ch;
            if (lquit) return;
            if (leof) throw new IoErr(-1, "list in");
            if (lcount == 0)
            {
                ltype = 0;
                for (; ; )
                {
                    ch = LGetc();
                    switch (ch)
                    {
                        case -1: throw new IoErr(-1, "list in");
                        case ' ': case '\t': case '\n': continue;
                        case '/': lquit = true; goto loopend;
                        case ',': lcount = 1; goto loopend;
                        default: LUngetc(ch); goto rddata;
                    }
                }
            }
        rddata:
            switch (v.K)
            {
                case VK.I1: case VK.I2: case VK.I4: case VK.I8: LR(false, true); break;
                case VK.R4: case VK.R8: LR(false, false); break;
                case VK.L1: case VK.L2: case VK.L4: LL(); break;
                case VK.Ch: LCHAR(); break;
            }
            while ((ch = LGetc()) == ' ' || ch == '\t') { }
            if (ch != ',' || lcount > 1) LUngetc(ch);
            loopend:
            if (lquit) return;
            if (ltype != 0)
            {
                switch (v.K)
                {
                    case VK.I1: case VK.L1: v.I = (sbyte)lx; break;
                    case VK.I2: case VK.L2: v.I = (short)lx; break;
                    case VK.I4: case VK.L4: v.I = (int)lx; break;
                    case VK.I8: v.I = (long)lx; break;
                    case VK.R4: v.D = (float)lx; break;
                    case VK.R8: v.D = lx; break;
                    case VK.Ch:
                        {
                            var d = v.S.Span;
                            int n = Math.Min(d.Length, lchar.Length);
                            lchar.AsSpan(0, n).CopyTo(d);
                            d.Slice(n).Fill((byte)' ');
                            break;
                        }
                }
            }
            if (lcount > 0) lcount--;
        }

        // ================= NAMELIST (rsne.c, xwsne.c) =================
        static string nmlPending;
        static bool nmlGot1;
        internal static int nmlK0;

        internal static void StartNamelist(int unit, string group, bool read)
        {
            StartExternal(unit, null, read, true);
            nmlPending = null; nmlGot1 = false; pushq.Clear(); aquote = false;
            if (!read)
            {
                PutN((byte)'&');
                PutStr(group);
                PutN((byte)' ');
                aquote = true;
                return;
            }
            for (; ; )
            {
                int ch;
                for (; ; )
                {
                    ch = LGetc();
                    if (ch < 0) throw new IoErr(-1, "namelist read start ");
                    if (ch == '&' || ch == '$') break;
                    if (ch <= ' ') continue;
                    while ((ch = LGetc()) != '\n')
                        if (ch < 0) throw new IoErr(-1, "namelist read start ");
                }
                string got = NmlGetName();
                if (string.Equals(got, group, StringComparison.OrdinalIgnoreCase)) return;
                Console.Error.WriteLine("Skipping namelist \"" + got + "\": seeking namelist \"" + group + "\".");
                for (; ; )
                {
                    ch = LGetc();
                    if (ch < 0) throw new IoErr(-1, "namelist read start ");
                    if (ch == '/' || ch == '&' || ch == '$') { ERsle(); break; }
                    if (ch == '"' || ch == '\'')
                    {
                        int quote = ch;
                        for (; ; )
                        {
                            while ((ch = LGetc()) != quote) if (ch < 0) throw new IoErr(-1, "namelist read start ");
                            if ((ch = LGetc()) == quote) continue;
                            LUngetc(ch);
                            break;
                        }
                    }
                }
            }
        }

        static bool IsAlpha(int c) => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z';
        static bool IsAlnum(int c) => IsAlpha(c) || c >= '0' && c <= '9' || c == '_';

        static string NmlGetName()
        {
            var sb = new StringBuilder();
            int ch = LGetc();
            if (!IsAlpha(ch)) throw new IoErr(ch < 0 ? -1 : 115, "namelist read", ch >= 0);
            sb.Append((char)ch);
            while (IsAlnum(ch = LGetc())) sb.Append((char)ch);
            if (ch < 0) throw new IoErr(-1, "namelist read");
            LUngetc(ch);
            return sb.ToString();
        }

        internal static void NmlGuard(Action a)
        {
            if (status != 0) return;
            try { a(); } catch (IoErr e) { Fail(e); }
        }

        internal static void NmlVar(string name)
        {
            DoNewRec();
            PutN((byte)' ');
            PutStr(name);
            PutN((byte)' ');
            PutN((byte)'=');
        }

        internal static void NmlSep()
        {
            if (recpos + 2 >= Llen) { DoNewRec(); PutN((byte)' '); }
            PutN((byte)',');
            PutN((byte)' ');
        }

        internal static void NmlEnd()
        {
            if (recpos + 1 >= Llen) { DoNewRec(); PutN((byte)' '); }
            aquote = false;
            PutN((byte)'/');
        }

        static int NextNonBlank()
        {
            int ch;
            while ((ch = LGetc()) == ' ' || ch == '\t' || ch == '\n' || ch == '\r') { }
            return ch;
        }

        /// <summary>Reads the next "name =" or "name(subscripts) =" of a namelist input; returns the
        /// index of the variable, or -1 at the end of the group.</summary>
        internal static int NmlName(string[] names, int[] counts, int[][] dims)
        {
            if (status != 0 || lquit) return -1;
            try
            {
                string nm = nmlPending;
                nmlPending = null;
                if (nm == null)
                {
                    for (; ; )
                    {
                        int ch = LGetc();
                        if (ch < 0)
                        {
                            if (nmlGot1) return -1;
                            throw new IoErr(-1, "namelist read start ");
                        }
                        if (ch == '/' || ch == '$' || ch == '&') { lquit = true; return -1; }
                        if (ch <= ' ' || ch == ',') continue;
                        LUngetc(ch);
                        nm = NmlGetName();
                        break;
                    }
                }
                int idx = Array.FindIndex(names, n => string.Equals(n, nm, StringComparison.OrdinalIgnoreCase));
                if (idx < 0) throw new IoErr(119, "namelist read");
                int c = NextNonBlank();
                nmlK0 = 0;
                if (c == '(')
                {
                    var d = dims[idx];
                    var subs = new List<int>();
                    for (; ; )
                    {
                        int ch = NextNonBlank(), sign = 1;
                        if (ch == '-' || ch == '+') { sign = ch == '-' ? -1 : 1; ch = NextNonBlank(); }
                        if (ch < '0' || ch > '9') throw new IoErr(115, "namelist read");
                        int x = ch - '0';
                        while ((ch = LGetc()) >= '0' && ch <= '9') x = 10 * x + ch - '0';
                        while (ch == ' ' || ch == '\t' || ch == '\n') ch = LGetc();
                        subs.Add(sign * x);
                        if (ch == ',') continue;
                        if (ch == ')') break;
                        throw new IoErr(ch == ':' ? 123 : 115, "namelist read");
                    }
                    if (d == null) throw new IoErr(122, "namelist read");
                    if (subs.Count != d.Length / 2) throw new IoErr(115, "namelist read");
                    int stride = 1, k = 0;
                    for (int i = 0; i < subs.Count; i++)
                    {
                        int off = subs[i] - d[2 * i];
                        if (off < 0 || off >= d[2 * i + 1]) throw new IoErr(125, "namelist read");
                        k += off * stride;
                        stride *= d[2 * i + 1];
                    }
                    nmlK0 = k;
                    c = NextNonBlank();
                }
                if (c != '=') throw new IoErr(115, "namelist read");
                nmlGot1 = true;
                lcount = 0;
                lquit = false;
                return idx;
            }
            catch (IoErr e) { Fail(e); return -1; }
        }

        /// <summary>Before each value after the first of a variable: false at the end of the
        /// group or when the next thing is another variable's name.</summary>
        internal static bool NmlMore()
        {
            if (status != 0 || lquit) return false;
            if (lcount > 0) return true;
            try
            {
                int ch = NextNonBlank();
                if (ch < 0) { LUngetc(ch); return false; }
                if (ch == '/' || ch == '$' || ch == '&') { lquit = true; return false; }
                if (!IsAlpha(ch)) { LUngetc(ch); return true; }
                var id = new StringBuilder();
                id.Append((char)ch);
                int c;
                while (IsAlnum(c = LGetc())) id.Append((char)c);
                var after = new List<int>();
                while (c == ' ' || c == '\t' || c == '\n' || c == '\r') { after.Add(c); c = LGetc(); }
                if (c == '=' || c == '(') { nmlPending = id.ToString(); LUngetc(c); return false; }
                // a value that starts with a letter, such as T or F: give back what was read
                var back = new List<int>();
                foreach (char x in id.ToString()) back.Add(x);
                back.AddRange(after);
                if (c >= 0) back.Add(c);
                var rest = pushq.ToArray(); pushq.Clear();
                foreach (int x in back) pushq.Enqueue(x);
                foreach (int x in rest) pushq.Enqueue(x);
                return true;
            }
            catch (IoErr e) { Fail(e); return false; }
        }

        /// <summary>List-directed READ of a COMPLEX item.</summary>
        internal static void ItemComplexRead(ref double re, ref double im, bool dbl)
        {
            if (status != 0) return;
            if (!listio)
            {
                var a = new Val { K = dbl ? VK.R8 : VK.R4, D = re };
                Item(ref a);
                var b = new Val { K = dbl ? VK.R8 : VK.R4, D = im };
                Item(ref b);
                if (status == 0) { re = a.D; im = b.D; }
                return;
            }
            try
            {
                int ch;
                if (lquit) return;
                if (leof) throw new IoErr(-1, "list in");
                if (lcount == 0)
                {
                    ltype = 0;
                    for (; ; )
                    {
                        ch = LGetc();
                        if (ch < 0) throw new IoErr(-1, "list in");
                        if (ch == ' ' || ch == '\t' || ch == '\n') continue;
                        if (ch == '/') { lquit = true; return; }
                        if (ch == ',') { lcount = 1; goto loopend; }
                        LUngetc(ch);
                        break;
                    }
                }
                LC();
                while ((ch = LGetc()) == ' ' || ch == '\t') { }
                if (ch != ',' || lcount > 1) LUngetc(ch);
                loopend:
                if (lquit) return;
                if (ltype != 0)
                {
                    re = dbl ? lx : (float)lx;
                    im = dbl ? ly : (float)ly;
                }
                if (lcount > 0) lcount--;
            }
            catch (IoErr e) { Fail(e); }
        }
    }
}
