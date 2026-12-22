using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpFortran.Compiler
{
    /// <summary>Compile-time constant arithmetic for PARAMETER values, array bounds, CHARACTER
    /// lengths and DATA. REAL is computed in single precision, as the program would.</summary>
    public static class Fold
    {
        public static int Rank(BT b) => b switch
        {
            BT.Int1 => 1, BT.Int2 => 2, BT.Int4 => 3, BT.Int8 => 4, BT.Real4 => 5, BT.Real8 => 6, BT.Cplx8 => 7, BT.Cplx16 => 8, _ => 0,
        };

        /// <summary>Result type of a mixed-mode arithmetic operation.</summary>
        public static Ty Arith(Ty a, Ty b)
        {
            if (a.B == BT.Real8 && b.B == BT.Cplx8 || a.B == BT.Cplx8 && b.B == BT.Real8) return Ty.DCplx;
            var t = Rank(a.B) >= Rank(b.B) ? a : b;
            if (t.B == BT.Int1 || t.B == BT.Int2) return Ty.Int;
            return new Ty(t.B);
        }

        public static Const Convert(Const c, Ty t)
        {
            if (c == null) return null;
            if (t.B == c.T.B && !t.IsChar) return c;
            var r = new Const { T = t };
            if (t.IsChar)
            {
                if (!c.T.IsChar) return null;
                int n = t.Len > 0 ? t.Len : c.S.Length;
                r.S = new byte[n];
                for (int i = 0; i < n; i++) r.S[i] = i < c.S.Length ? c.S[i] : (byte)' ';
                r.T = Ty.Chr(n);
                return r;
            }
            if (t.IsLog) { if (!c.T.IsLog) return null; r.L = c.L; return r; }
            if (c.T.IsChar)
            {
                // Hollerith / character constant into a numeric variable: its bytes
                int size = Size(t);
                var bytes = new byte[8];
                for (int i = 0; i < size && i < 8; i++) bytes[i] = i < c.S.Length ? c.S[i] : (byte)' ';
                long bits = BitConverter.ToInt64(bytes, 0);
                switch (t.B)
                {
                    case BT.Int1: r.I = (sbyte)bits; break;
                    case BT.Int2: r.I = (short)bits; break;
                    case BT.Int4: r.I = (int)bits; break;
                    case BT.Int8: r.I = bits; break;
                    case BT.Real4: r.D = BitConverter.Int32BitsToSingle((int)bits); break;
                    case BT.Real8: r.D = BitConverter.Int64BitsToDouble(bits); break;
                    default: return null;
                }
                return r;
            }
            if (c.T.IsLog) return null;
            double re = c.T.IsInt ? c.I : c.D, im = c.T.IsCplx ? c.Im : 0;
            switch (t.B)
            {
                case BT.Int1: r.I = (sbyte)Trunc(re); break;
                case BT.Int2: r.I = (short)Trunc(re); break;
                case BT.Int4: r.I = c.T.IsInt ? (int)c.I : (int)Trunc(re); break;
                case BT.Int8: r.I = c.T.IsInt ? c.I : Trunc(re); break;
                case BT.Real4: r.D = c.T.IsInt ? (float)c.I : (float)re; break;
                case BT.Real8: r.D = c.T.IsInt ? c.I : re; break;
                case BT.Cplx8: r.D = c.T.IsInt ? (float)c.I : (float)re; r.Im = (float)im; break;
                case BT.Cplx16: r.D = c.T.IsInt ? c.I : re; r.Im = im; break;
                default: return null;
            }
            return r;
        }

        static long Trunc(double d) => (long)Math.Truncate(d);

        public static int Size(Ty t) => t.B switch
        {
            BT.Int1 or BT.Log1 => 1, BT.Int2 or BT.Log2 => 2, BT.Int4 or BT.Log4 or BT.Real4 => 4,
            BT.Int8 or BT.Real8 or BT.Cplx8 => 8, BT.Cplx16 => 16, BT.Char => Math.Max(t.Len, 0), BT.Deriv => DerivSize(t.TypeName), _ => 0,
        };

        public static Func<string, int> DerivSize = _ => 0;

        public static Const Neg(Const c)
        {
            if (c == null || !c.T.IsNum) return null;
            var r = new Const { T = c.T };
            if (c.T.IsInt) r.I = c.T.B == BT.Int8 ? -c.I : (int)-c.I;
            else if (c.T.B == BT.Real4) r.D = -(float)c.D;
            else { r.D = -c.D; r.Im = -c.Im; }
            return r;
        }

        public static Const Bin(string op, Const a, Const b)
        {
            if (a == null || b == null) return null;
            if (op == "//")
            {
                if (!a.T.IsChar || !b.T.IsChar) return null;
                var s = a.S.Concat(b.S).ToArray();
                return new Const { T = Ty.Chr(s.Length), S = s };
            }
            if (op == "AND" || op == "OR" || op == "EQV" || op == "NEQV")
            {
                if (!a.T.IsLog || !b.T.IsLog) return null;
                bool v = op switch { "AND" => a.L && b.L, "OR" => a.L || b.L, "EQV" => a.L == b.L, _ => a.L != b.L };
                return new Const { T = Ty.Log, L = v };
            }
            if (op is "EQ" or "NE" or "LT" or "LE" or "GT" or "GE")
            {
                int cmp;
                if (a.T.IsChar && b.T.IsChar) cmp = CharCmp(a.S, b.S);
                else if (a.T.IsNum && b.T.IsNum)
                {
                    var t = Arith(a.T, b.T);
                    var x = Convert(a, t); var y = Convert(b, t);
                    if (t.IsCplx)
                    {
                        if (op != "EQ" && op != "NE") return null;
                        cmp = x.D == y.D && x.Im == y.Im ? 0 : 1;
                    }
                    else cmp = t.IsInt ? x.I.CompareTo(y.I) : x.D.CompareTo(y.D);
                }
                else return null;
                bool v = op switch { "EQ" => cmp == 0, "NE" => cmp != 0, "LT" => cmp < 0, "LE" => cmp <= 0, "GT" => cmp > 0, _ => cmp >= 0 };
                return new Const { T = Ty.Log, L = v };
            }
            if (!a.T.IsNum || !b.T.IsNum) return null;
            if (op == "**") return Pow(a, b);
            var rt = Arith(a.T, b.T);
            var p = Convert(a, rt); var q = Convert(b, rt);
            var r = new Const { T = rt };
            switch (rt.B)
            {
                case BT.Int4:
                case BT.Int8:
                    {
                        long x = p.I, y = q.I, v;
                        switch (op)
                        {
                            case "+": v = x + y; break;
                            case "-": v = x - y; break;
                            case "*": v = x * y; break;
                            case "/": if (y == 0) return null; v = x / y; break;
                            default: return null;
                        }
                        r.I = rt.B == BT.Int4 ? (int)v : v;
                        return r;
                    }
                case BT.Real4:
                    {
                        float x = (float)p.D, y = (float)q.D;
                        r.D = op switch { "+" => x + y, "-" => x - y, "*" => x * y, "/" => x / y, _ => float.NaN };
                        return r;
                    }
                case BT.Real8:
                    {
                        double x = p.D, y = q.D;
                        r.D = op switch { "+" => x + y, "-" => x - y, "*" => x * y, "/" => x / y, _ => double.NaN };
                        return r;
                    }
                default:
                    return null; // complex arithmetic isn't folded
            }
        }

        static int CharCmp(byte[] a, byte[] b)
        {
            int n = Math.Max(a.Length, b.Length);
            for (int i = 0; i < n; i++)
            {
                int x = i < a.Length ? a[i] : ' ', y = i < b.Length ? b[i] : ' ';
                if (x != y) return x - y;
            }
            return 0;
        }

        static Const Pow(Const a, Const b)
        {
            if (b.T.IsInt && a.T.IsInt)
            {
                int x = (int)a.I, n = (int)b.I, pw;
                if (n <= 0)
                {
                    if (n == 0 || x == 1) return new Const { T = Ty.Int, I = 1 };
                    if (x != -1) return x == 0 ? null : new Const { T = Ty.Int, I = 0 };
                    n = -n;
                }
                uint u = (uint)n;
                for (pw = 1; ; ) { if ((u & 1) != 0) pw *= x; if ((u >>= 1) != 0) x *= x; else break; }
                return new Const { T = Ty.Int, I = pw };
            }
            if (b.T.IsInt && a.T.IsReal)
            {
                int k = (int)b.I;
                if (a.T.B == BT.Real4)
                {
                    float x = (float)a.D;
                    float v = k >= 2 ? PowK(x, k) : k == 1 ? x : (float)PowDI(x, k);
                    return new Const { T = Ty.Real, D = v };
                }
                double d = k >= 2 ? PowK(a.D, k) : k == 1 ? a.D : PowDI(a.D, k);
                return new Const { T = Ty.Dbl, D = d };
            }
            if ((a.T.IsReal || a.T.IsInt) && b.T.IsReal)
            {
                var t = Arith(a.T, b.T);
                var x = Convert(a, t); var y = Convert(b, t);
                double v = Math.Pow(x.D, y.D);
                return new Const { T = t, D = t.B == BT.Real4 ? (float)v : v };
            }
            return null;
        }

        public static float PowK(float x, int k) { float t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); float t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }
        public static double PowK(double x, int k) { double t1 = x; for (; (k & 1) == 0 && k > 2; k >>= 1) t1 *= t1; if (k == 2) return t1 * t1; if (k == 3) return t1 * (t1 * t1); double t2 = t1; for (k >>= 1; k > 1; k >>= 1) { t1 *= t1; if ((k & 1) != 0) t2 *= t1; } return t2 * (t1 * t1); }
        static double PowDI(double x, int n)
        {
            double pow = 1;
            if (n != 0)
            {
                if (n < 0) { n = -n; x = 1 / x; }
                for (uint u = (uint)n; ; ) { if ((u & 1) != 0) pow *= x; if ((u >>= 1) != 0) x *= x; else break; }
            }
            return pow;
        }

        // ---------------- C# literals ----------------

        public static string CsString(byte[] s)
        {
            var sb = new System.Text.StringBuilder("\"");
            foreach (byte c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c < 32 || c > 126) sb.Append("\\u" + c.ToString("X4"));
                else sb.Append((char)c);
            }
            return sb.Append('"').ToString();
        }

        public static string CsString(string s) => CsString(System.Text.Encoding.Latin1.GetBytes(s));

        public static string FloatLit(float f)
        {
            if (float.IsNaN(f)) return "float.NaN";
            if (float.IsPositiveInfinity(f)) return "float.PositiveInfinity";
            if (float.IsNegativeInfinity(f)) return "float.NegativeInfinity";
            string s = f.ToString("R", CultureInfo.InvariantCulture);
            return s + "f";
        }

        public static string DoubleLit(double d)
        {
            if (double.IsNaN(d)) return "double.NaN";
            if (double.IsPositiveInfinity(d)) return "double.PositiveInfinity";
            if (double.IsNegativeInfinity(d)) return "double.NegativeInfinity";
            string s = d.ToString("R", CultureInfo.InvariantCulture);
            return s + "d";
        }
    }
}
