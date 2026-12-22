using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace SpFortran.Runtime
{
    /// <summary>A run-time error that ends the program (an I/O error with no ERR=/IOSTAT=, a
    /// substring out of range ...). The message goes to standard error.</summary>
    public sealed class FortranError : Exception
    {
        public readonly int ExitCode;
        public FortranError(string message, int exitCode = 1) : base(message) { ExitCode = exitCode; }
    }

    /// <summary>STOP: unwinds to F.Run, which flushes the files and ends the process.</summary>
    public sealed class FortranStop : Exception
    {
        public readonly int ExitCode;
        public FortranStop(int code) { ExitCode = code; }
    }

    /// <summary>The run-time library entry points the generated C# calls (the generated code
    /// refers to this class as __F).</summary>
    public static class F
    {
        // ================= program start and end =================

        /// <summary>Runs the main program: sets up units 0/5/6, catches STOP and run-time errors,
        /// flushes and closes every file at the end (libf2c's main + f_exit).</summary>
        public static int Run(string[] args, Action main)
        {
            F.args = args;
            Fio.Init();
            // test safety net: SPFORTRAN_TIME_LIMIT=seconds ends a runaway program (exit code 124)
            if (int.TryParse(Environment.GetEnvironmentVariable("SPFORTRAN_TIME_LIMIT"), out int secs) && secs > 0)
            {
                var t = new System.Threading.Thread(() =>
                {
                    System.Threading.Thread.Sleep(secs * 1000);
                    try { Fio.FlushAll(); } catch { }
                    Console.Error.WriteLine("SPFORTRAN_TIME_LIMIT: stopped after " + secs + " s");
                    Environment.Exit(124);
                }) { IsBackground = true };
                t.Start();
            }
            int code = 0;
            // a big stack so deep recursion works (the memory is only used when needed)
            var th = new System.Threading.Thread(() => code = RunMain(main), 512 * 1024 * 1024);
            th.Start();
            th.Join();
            Fio.CloseAll();
            return code;
        }

        static int RunMain(Action main)
        {
            int code = 0;
            try { main(); }
            catch (FortranStop s) { code = s.ExitCode; }
            catch (FortranError e)
            {
                Fio.FlushAll();
                Console.Error.WriteLine(e.Message);
                code = e.ExitCode;
            }
            catch (IndexOutOfRangeException)
            {
                Fio.FlushAll();
                Console.Error.WriteLine("Subscript out of range.");
                code = 1;
            }
            catch (DivideByZeroException)
            {
                Fio.FlushAll();
                Console.Error.WriteLine("Integer divide by zero.");
                code = 1;
            }
            return code;
        }

        static string[] args = Array.Empty<string>();

        static void ErrText(string s)
        {
            Fio.FlushAll();
            var e = Console.OpenStandardError();
            var b = Encoding.Latin1.GetBytes(s);
            e.Write(b, 0, b.Length);
            e.Flush();
        }

        /// <summary>STOP, STOP n, STOP 'text' (libf2c s_stop: the message goes to standard error).</summary>
        public static void Stop() => throw new FortranStop(0);
        public static void Stop(string code)
        {
            ErrText("STOP " + code + " statement executed\n");
            throw new FortranStop(0);
        }
        public static void Stop(FStr text) => Stop(text.ToString());

        /// <summary>PAUSE (libf2c s_paus): waits until the user types "go".</summary>
        public static void Pause(string text)
        {
            ErrText("PAUSE " + (text.Length > 0 ? " " + text : "") + " statement executed\n");
            ErrText("To resume execution, type go.  Other input will terminate the job.\n");
            var u = Fio.GetUnit(5, true);
            if (u.Getc() != 'g' || u.Getc() != 'o' || u.Getc() != '\n')
            {
                ErrText("STOP\n");
                throw new FortranStop(0);
            }
        }

        // ================= temporaries =================

        /// <summary>A fresh variable holding v, for passing an expression or a constant to a
        /// dummy argument (Fortran passes everything by reference).</summary>
        public static ref T Tmp<T>(T v) => ref new Box<T>(v).V;

        // ================= I/O statements =================
        // flags: 1 = ERR= given, 2 = END= given, 4 = IOSTAT= given. Without them an error stops the
        // program with libf2c's message; with them End() returns the IOSTAT value.

        public static void Wsfe(int unit, string fmt, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartExternal(unit, fmt, false, false)); }
        public static void Rsfe(int unit, string fmt, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartExternal(unit, fmt, true, false)); }
        // NAMELIST (libf2c s_wsne / s_rsne)
        public static void Wsnl(int unit, string group, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartNamelist(unit, group, false)); }
        public static void Rsnl(int unit, string group, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartNamelist(unit, group, true)); }
        public static void NmlVar(string name) => Fio.NmlGuard(() => Fio.NmlVar(name));
        public static void NmlSep() => Fio.NmlGuard(Fio.NmlSep);
        public static void NmlEnd() => Fio.NmlGuard(Fio.NmlEnd);
        public static int NmlName(string[] names, int[] counts, int[][] dims) => Fio.NmlName(names, counts, dims);
        public static bool NmlMore() => Fio.NmlMore();
        public static int NmlK0 => Fio.nmlK0;

        public static void Wsle(int unit, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartExternal(unit, null, false, true)); }
        public static void Rsle(int unit, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartExternal(unit, null, true, true)); }
        public static void Wsfe(int unit, FStr fmt, int flags = 0) => Wsfe(unit, fmt.ToString(), flags);
        public static void Rsfe(int unit, FStr fmt, int flags = 0) => Rsfe(unit, fmt.ToString(), flags);

        /// <summary>WRITE to an internal file (a CHARACTER variable: one record).</summary>
        public static void Wsfi(FStr buf, string fmt, int flags = 0) => Begin(flags, () => Fio.StartInternal(buf.B, buf.Off, buf.Len, 1, fmt, false));
        public static void Rsfi(FStr buf, string fmt, int flags = 0) => Begin(flags, () => Fio.StartInternal(buf.B, buf.Off, buf.Len, 1, fmt, true));
        /// <summary>Internal file that is a CHARACTER array: one record per element.</summary>
        public static void Wsfi(FChars buf, int nrec, string fmt, int flags = 0) => Begin(flags, () => Fio.StartInternal(buf.B, buf.Off, buf.ElemLen, nrec, fmt, false));
        public static void Rsfi(FChars buf, int nrec, string fmt, int flags = 0) => Begin(flags, () => Fio.StartInternal(buf.B, buf.Off, buf.ElemLen, nrec, fmt, true));
        public static void Wsfi(FStr buf, FStr fmt, int flags = 0) => Wsfi(buf, fmt.ToString(), flags);
        public static void Rsfi(FStr buf, FStr fmt, int flags = 0) => Rsfi(buf, fmt.ToString(), flags);

        static void Begin(int flags, Action start)
        {
            Fio.BeginStmt(flags);
            try { start(); }
            catch (IoErr e) { Fio.FailStart(e); }
            catch (IOException e) { Fio.FailStart(new IoErr(126, e.Message)); }
        }

        /// <summary>List-directed I/O on an internal file.</summary>
        public static void Wsli(FStr buf, int flags = 0) => Begin(flags, () => Fio.StartInternalList(buf.B, buf.Off, buf.Len, 1, false));
        public static void Rsli(FStr buf, int flags = 0) => Begin(flags, () => Fio.StartInternalList(buf.B, buf.Off, buf.Len, 1, true));
        public static void Wsli(FChars buf, int nrec, int flags = 0) => Begin(flags, () => Fio.StartInternalList(buf.B, buf.Off, buf.ElemLen, nrec, false));
        public static void Rsli(FChars buf, int nrec, int flags = 0) => Begin(flags, () => Fio.StartInternalList(buf.B, buf.Off, buf.ElemLen, nrec, true));

        /// <summary>Unformatted sequential WRITE / READ.</summary>
        public static void Wsue(int unit, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartUnf(unit, false, 0, false)); }
        public static void Rsue(int unit, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartUnf(unit, true, 0, false)); }
        /// <summary>Unformatted direct-access WRITE / READ of record rec.</summary>
        public static void Wdue(int unit, int rec, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartUnf(unit, false, rec, true)); }
        public static void Rdue(int unit, int rec, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartUnf(unit, true, rec, true)); }
        /// <summary>Formatted direct-access WRITE / READ of record rec.</summary>
        public static void Wdfe(int unit, int rec, string fmt, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartDfe(unit, rec, fmt, false)); }
        public static void Rdfe(int unit, int rec, string fmt, int flags = 0) { Fio.Init(); Begin(flags, () => Fio.StartDfe(unit, rec, fmt, true)); }
        public static void Wdfe(int unit, int rec, FStr fmt, int flags = 0) => Wdfe(unit, rec, fmt.ToString(), flags);
        public static void Rdfe(int unit, int rec, FStr fmt, int flags = 0) => Rdfe(unit, rec, fmt.ToString(), flags);

        /// <summary>INQUIRE by unit (file null) or by file (unit -1).</summary>
        public static Inq Inquire(int unit, string file, int flags) => Fio.Inquire(unit, file, flags);
        /// <summary>Store an INQUIRE answer, leaving the variable alone when there is none.</summary>
        public static void Set(FStr target, string v) { if (v != null) target.Assign(FStr.Lit(v)); }
        public static void Set(ref int target, int? v) { if (v.HasValue) target = v.Value; }

        /// <summary>Ends the I/O statement; returns the IOSTAT value (0, -1 end of file, &gt;0 error).</summary>
        public static int End() => Fio.End();

        // write items
        public static void W(int x) { var v = new Val { K = VK.I4, I = x }; Fio.Item(ref v); }
        public static void W(short x) { var v = new Val { K = VK.I2, I = x }; Fio.Item(ref v); }
        public static void W(sbyte x) { var v = new Val { K = VK.I1, I = x }; Fio.Item(ref v); }
        public static void W(long x) { var v = new Val { K = VK.I8, I = x }; Fio.Item(ref v); }
        public static void W(float x) { var v = new Val { K = VK.R4, D = x }; Fio.Item(ref v); }
        public static void W(double x) { var v = new Val { K = VK.R8, D = x }; Fio.Item(ref v); }
        public static void W(bool x) { var v = new Val { K = VK.L4, I = x ? 1 : 0 }; Fio.Item(ref v); }
        public static void W(FStr x) { var v = new Val { K = VK.Ch, S = x }; Fio.Item(ref v); }
        public static void W(C8 x) => Fio.ItemComplex(x.Re, x.Im, false);
        public static void W(C16 x) => Fio.ItemComplex(x.Re, x.Im, true);

        // read items
        public static void R(ref int x) { var v = new Val { K = VK.I4, I = x }; Fio.Item(ref v); x = (int)v.I; }
        public static void R(ref short x) { var v = new Val { K = VK.I2, I = x }; Fio.Item(ref v); x = (short)v.I; }
        public static void R(ref sbyte x) { var v = new Val { K = VK.I1, I = x }; Fio.Item(ref v); x = (sbyte)v.I; }
        public static void R(ref long x) { var v = new Val { K = VK.I8, I = x }; Fio.Item(ref v); x = v.I; }
        public static void R(ref float x) { var v = new Val { K = VK.R4, D = x }; Fio.Item(ref v); x = (float)v.D; }
        public static void R(ref double x) { var v = new Val { K = VK.R8, D = x }; Fio.Item(ref v); x = v.D; }
        public static void R(ref bool x) { var v = new Val { K = VK.L4, I = x ? 1 : 0 }; Fio.Item(ref v); x = v.I != 0; }
        public static void R(FStr x) { var v = new Val { K = VK.Ch, S = x }; Fio.Item(ref v); }
        public static void R(ref C8 x) { double re = x.Re, im = x.Im; Fio.ItemComplexRead(ref re, ref im, false); x = new C8((float)re, (float)im); }
        public static void R(ref C16 x) { double re = x.Re, im = x.Im; Fio.ItemComplexRead(ref re, ref im, true); x = new C16(re, im); }

        // ================= file statements =================

        /// <summary>OPEN. Strings are null when the specifier is absent. Returns IOSTAT.</summary>
        public static int Open(int unit, string file, string status, string access, string form, int recl, string blank, int flags)
            => Fio.Open(unit, file, status, access, form, recl, blank, flags);
        public static int Close(int unit, string status, int flags) => Fio.Close(unit, status, flags);
        public static int Rewind(int unit, int flags) => Fio.Rewind(unit, flags);
        public static int Backspace(int unit, int flags) => Fio.Backspace(unit, flags);
        public static int Endfile(int unit, int flags) => Fio.Endfile(unit, flags);
        public static string S(FStr s) => s.ToString();

        // ================= CHARACTER =================

        public static FStr Cat(FStr a, FStr b)
        {
            var r = new byte[a.Len + b.Len];
            Buffer.BlockCopy(a.B, a.Off, r, 0, a.Len);
            Buffer.BlockCopy(b.B, b.Off, r, a.Len, b.Len);
            return new FStr(r, 0, r.Length);
        }
        public static FStr Cat(params FStr[] parts)
        {
            int n = 0;
            foreach (var p in parts) n += p.Len;
            var r = new byte[n];
            n = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p.B, p.Off, r, n, p.Len); n += p.Len; }
            return new FStr(r, 0, r.Length);
        }

        /// <summary>s_cmp: compare as if the shorter were padded with blanks.</summary>
        public static int Cmp(FStr a, FStr b)
        {
            int la = a.Len, lb = b.Len, n = Math.Min(la, lb);
            for (int i = 0; i < n; i++)
            {
                int d = a[i] - b[i];
                if (d != 0) return d;
            }
            for (int i = n; i < la; i++) if (a[i] != ' ') return a[i] - ' ';
            for (int i = n; i < lb; i++) if (b[i] != ' ') return ' ' - b[i];
            return 0;
        }

        public static bool Lge(FStr a, FStr b) => Cmp(a, b) >= 0;
        public static bool Lgt(FStr a, FStr b) => Cmp(a, b) > 0;
        public static bool Lle(FStr a, FStr b) => Cmp(a, b) <= 0;
        public static bool Llt(FStr a, FStr b) => Cmp(a, b) < 0;

        /// <summary>INDEX (i_indx): position of b in a, or 0.</summary>
        public static int LenTrim(FStr a)
        {
            int n = a.Len;
            while (n > 0 && a[n - 1] == (byte)' ') n--;
            return n;
        }

        public static FStr Trim(FStr a) => a.Sub(1, LenTrim(a));

        public static FStr Adjustl(FStr a)
        {
            var r = FStr.New(a.Len);
            int i = 0;
            while (i < a.Len && a[i] == (byte)' ') i++;
            r.Assign(a.Sub(i + 1));
            return r;
        }

        public static int Index(FStr a, FStr b)
        {
            int n = a.Len - b.Len + 1;
            for (int i = 0; i < n; i++)
            {
                int j = 0;
                while (j < b.Len && a[i + j] == b[j]) j++;
                if (j == b.Len) return i + 1;
            }
            return 0;
        }

        public static int Ichar(FStr a) => a.Len > 0 ? a[0] : 0;
        public static FStr Char(int c) => new FStr(new[] { (byte)c }, 0, 1);

        // ================= intrinsics (libf2c) =================

        public static int Abs(int x) => x >= 0 ? x : -x;
        public static float Abs(float x) => x >= 0 ? x : -x;
        public static double Abs(double x) => x >= 0 ? x : -x;

        public static int Mod(int a, int b) => a % b;
        /// <summary>AMOD (r_mod).</summary>
        public static float Mod(float x, float y)
        {
            double q = (double)x / y;
            q = q >= 0 ? Math.Floor(q) : -Math.Floor(-q);
            return (float)(x - y * q);
        }
        public static double Mod(double x, double y)
        {
            double q = x / y;
            q = q >= 0 ? Math.Floor(q) : -Math.Floor(-q);
            return x - y * q;
        }

        public static int Sign(int a, int b) { int x = a >= 0 ? a : -a; return b >= 0 ? x : -x; }
        public static float Sign(float a, float b) { double x = a >= 0 ? a : -a; return (float)(b >= 0 ? x : -x); }
        public static double Sign(double a, double b) { double x = a >= 0 ? a : -a; return b >= 0 ? x : -x; }

        public static int Dim(int a, int b) => a > b ? a - b : 0;
        public static float Dim(float a, float b) => (float)(a > b ? (double)a - b : 0);
        public static double Dim(double a, double b) => a > b ? a - b : 0;

        public static float Aint(float x) => (float)(x >= 0 ? Math.Floor((double)x) : -Math.Floor(-(double)x));
        public static double Aint(double x) => x >= 0 ? Math.Floor(x) : -Math.Floor(-x);
        public static float Anint(float x) => (float)(x >= 0 ? Math.Floor(x + .5) : -Math.Floor(.5 - x));
        public static double Anint(double x) => x >= 0 ? Math.Floor(x + .5) : -Math.Floor(.5 - x);
        public static int Nint(float x) => (int)(x >= 0 ? Math.Floor(x + .5) : -Math.Floor(.5 - x));
        public static int Nint(double x) => (int)(x >= 0 ? Math.Floor(x + .5) : -Math.Floor(.5 - x));

        /// <summary>INT/IFIX/IDINT: truncation toward zero.</summary>
        public static int Int(float x) => (int)x;
        public static int Int(double x) => (int)x;

        public static int Max(int a, int b) => a >= b ? a : b;
        public static float Max(float a, float b) => a >= b ? a : b;
        public static double Max(double a, double b) => a >= b ? a : b;
        public static int Min(int a, int b) => a <= b ? a : b;
        public static float Min(float a, float b) => a <= b ? a : b;
        public static double Min(double a, double b) => a <= b ? a : b;

        // single-precision functions go through the double C library function, as f2c's code does
        public static float Sqrt(float x) => (float)Math.Sqrt(x);
        public static float Exp(float x) => (float)Math.Exp(x);
        public static float Log(float x) => (float)Math.Log(x);
        public static float Log10(float x) => (float)Math.Log10(x);
        public static float Sin(float x) => (float)Math.Sin(x);
        public static float Cos(float x) => (float)Math.Cos(x);
        public static float Tan(float x) => (float)Math.Tan(x);
        public static float Asin(float x) => (float)Math.Asin(x);
        public static float Acos(float x) => (float)Math.Acos(x);
        public static float Atan(float x) => (float)Math.Atan(x);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Sinh(float x) => (float)Math.Sinh(x);
        public static float Cosh(float x) => (float)Math.Cosh(x);
        public static float Tanh(float x) => (float)Math.Tanh(x);
        public static double Sqrt(double x) => Math.Sqrt(x);
        public static double Exp(double x) => Math.Exp(x);
        public static double Log(double x) => Math.Log(x);
        public static double Log10(double x) => Math.Log10(x);
        public static double Sin(double x) => Math.Sin(x);
        public static double Cos(double x) => Math.Cos(x);
        public static double Tan(double x) => Math.Tan(x);
        public static double Asin(double x) => Math.Asin(x);
        public static double Acos(double x) => Math.Acos(x);
        public static double Atan(double x) => Math.Atan(x);
        public static double Atan2(double y, double x) => Math.Atan2(y, x);
        public static double Sinh(double x) => Math.Sinh(x);
        public static double Cosh(double x) => Math.Cosh(x);
        public static double Tanh(double x) => Math.Tanh(x);

        // ---- powers ----

        /// <summary>pow_ii.</summary>
        public static int Pow(int x, int n)
        {
            int pow;
            if (n <= 0)
            {
                if (n == 0 || x == 1) return 1;
                if (x != -1) return x == 0 ? 1 / x : 0;
                n = -n;
            }
            uint u = (uint)n;
            for (pow = 1; ; )
            {
                if ((u & 1) != 0) pow *= x;
                if ((u >>= 1) != 0) x *= x;
                else break;
            }
            return pow;
        }

        /// <summary>pow_ri: REAL ** INTEGER, computed in double.</summary>
        public static float Pow(float a, int n) => (float)Pow((double)a, n);

        /// <summary>pow_di.</summary>
        public static double Pow(double x, int n)
        {
            double pow = 1;
            if (n != 0)
            {
                if (n < 0) { n = -n; x = 1 / x; }
                for (uint u = (uint)n; ; )
                {
                    if ((u & 1) != 0) pow *= x;
                    if ((u >>= 1) != 0) x *= x;
                    else break;
                }
            }
            return pow;
        }

        public static float Pow(float a, float b) => (float)Math.Pow(a, b);
        public static double Pow(double a, double b) => Math.Pow(a, b);

        /// <summary>X ** k for a constant k &gt;= 2, multiplied out the way f2c's putpower does it
        /// (so REAL results round exactly as the f2c-compiled program's do).</summary>
        public static int PowK(int x, int k) { int t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); int t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }
        public static float PowK(float x, int k) { float t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); float t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }
        public static double PowK(double x, int k) { double t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); double t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }
        public static C8 PowK(C8 x, int k) { C8 t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); C8 t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }
        public static C16 PowK(C16 x, int k) { C16 t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); C16 t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }

        /// <summary>pow_ci / pow_zi.</summary>
        public static C8 Pow(C8 a, int n) { var r = Pow(new C16(a.Re, a.Im), n); return new C8((float)r.Re, (float)r.Im); }
        public static C16 Pow(C16 a, int n)
        {
            double t;
            double qr = 1, qi = 0, xr, xi;
            if (n == 0) return new C16(1, 0);
            if (n < 0) { n = -n; var x = C16.Div(new C16(1, 0), a); xr = x.Re; xi = x.Im; }
            else { xr = a.Re; xi = a.Im; }
            for (uint u = (uint)n; ; )
            {
                if ((u & 1) != 0) { t = qr * xr - qi * xi; qi = qr * xi + qi * xr; qr = t; }
                if ((u >>= 1) != 0) { t = xr * xr - xi * xi; xi = 2 * xr * xi; xr = t; }
                else break;
            }
            return new C16(qr, qi);
        }

        // ---- COMPLEX functions (libf2c c_*.c / z_*.c) ----

        /// <summary>f__cabs.</summary>
        public static double Cabs(double real, double imag)
        {
            double temp;
            if (real < 0) real = -real;
            if (imag < 0) imag = -imag;
            if (imag > real) { temp = real; real = imag; imag = temp; }
            if (real + imag == real) return real;
            temp = imag / real;
            return real * Math.Sqrt(1.0 + temp * temp);
        }
        public static C8 Conjg(C8 z) => new C8(z.Re, -z.Im);
        public static C16 Conjg(C16 z) => new C16(z.Re, -z.Im);
        public static float Abs(C8 z) => (float)Cabs(z.Re, z.Im);
        public static double Abs(C16 z) => Cabs(z.Re, z.Im);

        public static C16 Sqrt(C16 z)
        {
            double mag, t, zi = z.Im, zr = z.Re, rr, ri;
            if ((mag = Cabs(zr, zi)) == 0.0) rr = ri = 0.0;
            else if (zr > 0)
            {
                rr = t = Math.Sqrt(0.5 * (mag + zr));
                t = zi / t;
                ri = 0.5 * t;
            }
            else
            {
                t = Math.Sqrt(0.5 * (mag - zr));
                if (zi < 0) t = -t;
                ri = t;
                t = zi / t;
                rr = 0.5 * t;
            }
            return new C16(rr, ri);
        }
        public static C16 Exp(C16 z) { double e = Math.Exp(z.Re); return new C16(e * Math.Cos(z.Im), e * Math.Sin(z.Im)); }
        public static C16 Log(C16 z) => new C16(Math.Log(Cabs(z.Re, z.Im)), Math.Atan2(z.Im, z.Re));
        public static C16 Sin(C16 z) => new C16(Math.Sin(z.Re) * Math.Cosh(z.Im), Math.Cos(z.Re) * Math.Sinh(z.Im));
        public static C16 Cos(C16 z) => new C16(Math.Cos(z.Re) * Math.Cosh(z.Im), -Math.Sin(z.Re) * Math.Sinh(z.Im));
        public static C8 Sqrt(C8 z) => (C8)Sqrt((C16)z);
        public static C8 Exp(C8 z) => (C8)Exp((C16)z);
        public static C8 Log(C8 z) => (C8)Log((C16)z);
        public static C8 Sin(C8 z) => (C8)Sin((C16)z);
        public static C8 Cos(C8 z) => (C8)Cos((C16)z);

        // ================= misc =================

        /// <summary>Command-line argument n (GETARG extension); 0 is the program name.</summary>
        public static void Getarg(int n, FStr s)
        {
            string a = n == 0 ? Environment.GetCommandLineArgs()[0] : n <= args.Length ? args[n - 1] : "";
            s.Assign(FStr.Lit(a));
        }
        // ---- library routines (libU77 style) ----
        public static void Getenv(FStr name, FStr value)
        {
            string v = Environment.GetEnvironmentVariable(name.ToString().TrimEnd()) ?? "";
            value.Assign(FStr.Lit(v));
        }
        /// <summary>SYSTEM(command): runs it through the command interpreter and returns its exit status.</summary>
        public static int Shell(FStr command)
        {
            Fio.FlushAll();
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c " + command.ToString().TrimEnd()) { UseShellExecute = false };
                using var p = System.Diagnostics.Process.Start(psi);
                p.WaitForExit();
                return p.ExitCode;
            }
            catch (Exception) { return -1; }
        }
        public static void Flush() => Fio.FlushAll();
        public static void Flush(int unit)
        {
            if (Fio.units.TryGetValue(unit, out var u) && u.Writing) { try { u.S.Flush(); } catch (IOException) { } }
        }
        public static void Abort()
        {
            ErrText("Fortran abort routine called\n");
            throw new FortranStop(134);
        }
        /// <summary>TIME(): seconds since 1970-01-01 UTC.</summary>
        public static int Time() => (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // ---- bit functions ----
        public static int Ishft(int i, int n) => n >= 32 || n <= -32 ? 0 : n >= 0 ? (int)((uint)i << n) : (int)((uint)i >> -n);
        public static long Ishft(long i, int n) => n >= 64 || n <= -64 ? 0 : n >= 0 ? (long)((ulong)i << n) : (long)((ulong)i >> -n);
        public static int Ishftc(int i, int n, int size = 32)
        {
            if (size <= 0 || size > 32) throw new ArgumentOutOfRangeException(nameof(size));
            n %= size; if (n < 0) n += size;
            uint mask = size == 32 ? uint.MaxValue : (1u << size) - 1, u = (uint)i, low = u & mask;
            uint rot = n == 0 ? low : ((low << n) | (low >> (size - n))) & mask;
            return (int)((u & ~mask) | rot);
        }
        public static long Ishftc(long i, int n, int size = 64)
        {
            if (size <= 0 || size > 64) throw new ArgumentOutOfRangeException(nameof(size));
            n %= size; if (n < 0) n += size;
            ulong mask = size == 64 ? ulong.MaxValue : (1UL << size) - 1, u = (ulong)i, low = u & mask;
            ulong rot = n == 0 ? low : ((low << n) | (low >> (size - n))) & mask;
            return (long)((u & ~mask) | rot);
        }
        public static int Ibits(int i, int pos, int len) => len <= 0 ? 0 : (int)(((uint)i >> pos) & (len >= 32 ? uint.MaxValue : (1u << len) - 1));
        public static long Ibits(long i, int pos, int len) => len <= 0 ? 0 : (long)(((ulong)i >> pos) & (len >= 64 ? ulong.MaxValue : (1UL << len) - 1));
        public static int Ibset(int i, int pos) => i | (int)(1u << pos);
        public static long Ibset(long i, int pos) => i | (long)(1UL << pos);
        public static int Ibclr(int i, int pos) => i & ~(int)(1u << pos);
        public static long Ibclr(long i, int pos) => i & ~(long)(1UL << pos);
        public static bool Btest(int i, int pos) => ((uint)i >> pos & 1u) != 0;
        public static bool Btest(long i, int pos) => ((ulong)i >> pos & 1UL) != 0;

        public static int Iargc() => args.Length;
    }

    /// <summary>COMPLEX (two REALs).</summary>
    [System.Diagnostics.DebuggerDisplay("({Re}, {Im})")]
    public struct C8
    {
        public float Re, Im;
        public C8(float re, float im) { Re = re; Im = im; }
        public static implicit operator C8(float x) => new C8(x, 0);
        public static explicit operator C8(C16 x) => new C8((float)x.Re, (float)x.Im);
        public static C8 operator +(C8 a, C8 b) => new C8(a.Re + b.Re, a.Im + b.Im);
        public static C8 operator -(C8 a, C8 b) => new C8(a.Re - b.Re, a.Im - b.Im);
        public static C8 operator -(C8 a) => new C8(-a.Re, -a.Im);
        public static C8 operator *(C8 a, C8 b) => new C8(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);
        /// <summary>c_div.</summary>
        public static C8 operator /(C8 a, C8 b)
        {
            var r = C16.Div(new C16(a.Re, a.Im), new C16(b.Re, b.Im), true);
            return new C8((float)r.Re, (float)r.Im);
        }
        public static bool operator ==(C8 a, C8 b) => a.Re == b.Re && a.Im == b.Im;
        public static bool operator !=(C8 a, C8 b) => !(a == b);
        public override bool Equals(object o) => o is C8 c && c == this;
        public override int GetHashCode() => HashCode.Combine(Re, Im);
    }

    /// <summary>DOUBLE COMPLEX.</summary>
    [System.Diagnostics.DebuggerDisplay("({Re}, {Im})")]
    public struct C16
    {
        public double Re, Im;
        public C16(double re, double im) { Re = re; Im = im; }
        public static implicit operator C16(double x) => new C16(x, 0);
        public static implicit operator C16(C8 x) => new C16(x.Re, x.Im);
        public static C16 operator +(C16 a, C16 b) => new C16(a.Re + b.Re, a.Im + b.Im);
        public static C16 operator -(C16 a, C16 b) => new C16(a.Re - b.Re, a.Im - b.Im);
        public static C16 operator -(C16 a) => new C16(-a.Re, -a.Im);
        public static C16 operator *(C16 a, C16 b) => new C16(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);
        public static C16 operator /(C16 a, C16 b) => Div(a, b);
        public static bool operator ==(C16 a, C16 b) => a.Re == b.Re && a.Im == b.Im;
        public static bool operator !=(C16 a, C16 b) => !(a == b);
        public override bool Equals(object o) => o is C16 c && c == this;
        public override int GetHashCode() => HashCode.Combine(Re, Im);

        /// <summary>c_div / z_div (Smith's method).</summary>
        public static C16 Div(C16 a, C16 b, bool single = false)
        {
            double ratio, den, abr, abi, cr, ci;
            if ((abr = b.Re) < 0.0) abr = -abr;
            if ((abi = b.Im) < 0.0) abi = -abi;
            if (abr <= abi)
            {
                if (abi == 0) throw new FortranError(single ? "complex division by zero" : "complex division by zero");
                ratio = b.Re / b.Im;
                den = b.Im * (1 + ratio * ratio);
                cr = (a.Re * ratio + a.Im) / den;
                ci = (a.Im * ratio - a.Re) / den;
            }
            else
            {
                ratio = b.Im / b.Re;
                den = b.Re * (1 + ratio * ratio);
                cr = (a.Re + a.Im * ratio) / den;
                ci = (a.Im - a.Re * ratio) / den;
            }
            return new C16(cr, ci);
        }
    }
}
