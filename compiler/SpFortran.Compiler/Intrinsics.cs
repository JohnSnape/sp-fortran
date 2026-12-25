using System;
using System.Collections.Generic;
using System.Linq;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        /// <summary>Fortran 77 intrinsic functions (generic and specific names). Returns null if
        /// the name isn't an intrinsic.</summary>
        X Intrinsic(string name, List<Expr> args)
        {
            X A(int i) => Expr(args[i]);
            void N(int n) { if (args.Count != n) throw Err(name + " takes " + n + " argument" + (n == 1 ? "" : "s")); }
            void Min2() { if (args.Count < 2) throw Err(name + " needs at least 2 arguments"); }

            // specific names force the argument type
            Ty? argT = name switch
            {
                "IABS" or "ISIGN" or "IDIM" or "MAX0" or "MIN0" or "AMAX0" or "AMIN0" or "FLOAT" or "CHAR" => Ty.Int,
                "ALOG" or "ALOG10" or "AMOD" or "AMAX1" or "AMIN1" or "MAX1" or "MIN1" or "IFIX" or "AINT" or "ANINT" or "NINT" => null,
                "DABS" or "DSQRT" or "DEXP" or "DLOG" or "DLOG10" or "DSIN" or "DCOS" or "DTAN" or "DASIN" or "DACOS" or "DATAN" or "DATAN2"
                    or "DSINH" or "DCOSH" or "DTANH" or "DMOD" or "DSIGN" or "DDIM" or "DMAX1" or "DMIN1" or "IDINT" or "SNGL" or "DINT" or "DNINT" or "IDNINT" => Ty.Dbl,
                "CABS" or "CSQRT" or "CEXP" or "CLOG" or "CSIN" or "CCOS" => Ty.Cplx,
                "CDABS" or "ZABS" or "CDSQRT" or "ZSQRT" or "CDEXP" or "ZEXP" or "CDLOG" or "ZLOG" or "CDSIN" or "ZSIN" or "CDCOS" or "ZCOS" => Ty.DCplx,
                _ => null,
            };
            X Arg(int i)
            {
                var x = A(i);
                if (argT is Ty t && x.T.IsNum && x.T.B != t.B) return new X(Conv(x, t), t);
                return x;
            }

            switch (name)
            {
                // ---- type conversion ----
                case "INT": case "IFIX": case "IDINT":
                    { N(1); var x = Arg(0); if (!x.T.IsNum) throw Err(name + " needs a number"); return new X(Conv(x, Ty.Int), Ty.Int); }
                case "REAL": case "FLOAT": case "SNGL":
                    { N(1); var x = Arg(0); if (!x.T.IsNum) throw Err(name + " needs a number"); return new X(Conv(x, Ty.Real), Ty.Real); }
                case "DBLE": case "DREAL":
                    { N(1); var x = Arg(0); if (!x.T.IsNum) throw Err(name + " needs a number"); return new X(Conv(x, Ty.Dbl), Ty.Dbl); }
                case "CMPLX": case "DCMPLX":
                    {
                        bool d = name == "DCMPLX";
                        if (args.Count == 1)
                        {
                            var x = A(0);
                            return new X(Conv(x, d ? Ty.DCplx : Ty.Cplx), d ? Ty.DCplx : Ty.Cplx);
                        }
                        N(2);
                        var re = A(0); var im = A(1);
                        return d ? new X("new C16(" + Conv(re, Ty.Dbl) + ", " + Conv(im, Ty.Dbl) + ")", Ty.DCplx)
                                 : new X("new C8(" + Conv(re, Ty.Real) + ", " + Conv(im, Ty.Real) + ")", Ty.Cplx);
                    }
                case "ICHAR": { N(1); var x = A(0); if (!x.T.IsChar) throw Err("ICHAR needs CHARACTER"); return new X("__F.Ichar(" + Strip(x.C) + ")", Ty.Int); }
                case "CHAR": { N(1); return new X("__F.Char(" + Strip(Conv(A(0), Ty.Int)) + ")", Ty.Chr(1)); }

                // ---- truncation and rounding ----
                case "AINT": case "DINT":
                    { N(1); var x = Arg(0); RealArg(x); return new X("__F.Aint(" + Strip(x.C) + ")", x.T); }
                case "ANINT": case "DNINT":
                    { N(1); var x = Arg(0); RealArg(x); return new X("__F.Anint(" + Strip(x.C) + ")", x.T); }
                case "NINT": case "IDNINT":
                    { N(1); var x = Arg(0); RealArg(x); return new X("__F.Nint(" + Strip(x.C) + ")", Ty.Int); }

                // ---- abs, mod, sign, dim, max, min ----
                case "ABS": case "IABS": case "DABS": case "CABS": case "CDABS": case "ZABS":
                    {
                        N(1);
                        var x = Arg(0);
                        if (!x.T.IsNum) throw Err(name + " needs a number");
                        var rt = x.T.B == BT.Cplx8 ? Ty.Real : x.T.B == BT.Cplx16 ? Ty.Dbl : x.T.IsInt ? Ty.Int : x.T;
                        string c = x.T.B == BT.Int8 ? "Math.Abs(" + Strip(x.C) + ")" : "__F.Abs(" + Strip(Conv(x, x.T.IsInt ? Ty.Int : x.T)) + ")";
                        return new X(c, x.T.B == BT.Int8 ? x.T : rt);
                    }
                case "MOD": case "AMOD": case "DMOD": return Two("Mod");
                case "SIGN": case "ISIGN": case "DSIGN": return Two("Sign");
                case "DIM": case "IDIM": case "DDIM": return Two("Dim");
                case "DPROD":
                    { N(2); return new X("((double)" + Paren(Conv(A(0), Ty.Real)) + " * (double)" + Paren(Conv(A(1), Ty.Real)) + ")", Ty.Dbl); }
                case "MAX": case "MAX0": case "AMAX1": case "DMAX1": case "AMAX0": case "MAX1":
                case "MIN": case "MIN0": case "AMIN1": case "DMIN1": case "AMIN0": case "MIN1":
                    {
                        Min2();
                        var xs = args.Select((e, i) => Arg(i)).ToList();
                        if (xs.Any(x => !x.T.IsNum || x.T.IsCplx)) throw Err(name + " needs INTEGER or REAL arguments");
                        var t = xs.Select(x => x.T).Aggregate(Fold.Arith);
                        string f = name.StartsWith("MAX") || name.StartsWith("AMAX") || name.StartsWith("DMAX") ? "__F.Max" : "__F.Min";
                        string c = Strip(Conv(xs[0], t));
                        for (int i = 1; i < xs.Count; i++) c = f + "(" + c + ", " + Strip(Conv(xs[i], t)) + ")";
                        Ty rt = name is "AMAX0" or "AMIN0" ? Ty.Real : name is "MAX1" or "MIN1" ? Ty.Int : t;
                        return new X(Conv(new X(c, t), rt), rt);
                    }

                // ---- mathematical functions ----
                case "SQRT": case "DSQRT": case "CSQRT": case "CDSQRT": case "ZSQRT": return Math1("Sqrt", true);
                case "EXP": case "DEXP": case "CEXP": case "CDEXP": case "ZEXP": return Math1("Exp", true);
                case "LOG": case "ALOG": case "DLOG": case "CLOG": case "CDLOG": case "ZLOG": return Math1("Log", true);
                case "LOG10": case "ALOG10": case "DLOG10": return Math1("Log10", false);
                case "SIN": case "DSIN": case "CSIN": case "CDSIN": case "ZSIN": return Math1("Sin", true);
                case "COS": case "DCOS": case "CCOS": case "CDCOS": case "ZCOS": return Math1("Cos", true);
                case "TAN": case "DTAN": return Math1("Tan", false);
                case "ASIN": case "DASIN": return Math1("Asin", false);
                case "ACOS": case "DACOS": return Math1("Acos", false);
                case "ATAN": case "DATAN": return Math1("Atan", false);
                case "SINH": case "DSINH": return Math1("Sinh", false);
                case "COSH": case "DCOSH": return Math1("Cosh", false);
                case "TANH": case "DTANH": return Math1("Tanh", false);
                case "ATAN2": case "DATAN2":
                    {
                        N(2);
                        var y = Arg(0); var x = Arg(1);
                        var t = Fold.Arith(y.T, x.T);
                        if (t.IsInt) t = Ty.Real;
                        if (t.IsCplx) throw Err("ATAN2 needs REAL arguments");
                        return new X("__F.Atan2(" + Strip(Conv(y, t)) + ", " + Strip(Conv(x, t)) + ")", t);
                    }

                // ---- complex ----
                case "AIMAG": case "DIMAG":
                    {
                        N(1); var x = A(0);
                        if (!x.T.IsCplx) throw Err("AIMAG needs COMPLEX");
                        return new X(Paren(x.C) + ".Im", x.T.B == BT.Cplx8 ? Ty.Real : Ty.Dbl);
                    }
                case "CONJG": case "DCONJG":
                    {
                        N(1); var x = A(0);
                        if (!x.T.IsCplx) throw Err("CONJG needs COMPLEX");
                        return new X("__F.Conjg(" + Strip(x.C) + ")", x.T);
                    }

                // ---- arrays ----
                case "SUM": case "PRODUCT": case "MAXVAL": case "MINVAL": case "COUNT": case "ANY": case "ALL": case "DOT_PRODUCT": return Reduction(name, args);
                case "MATMUL": return Matmul(args);
                case "TRANSPOSE": return Transpose(args);
                case "RESHAPE": return Reshape(args);
                case "SPREAD": return Spread(args);
                case "CSHIFT": return Cshift(args);
                case "EOSHIFT": return Eoshift(args);
                case "MAXLOC": case "MINLOC": return Loc(name, args);
                case "SHAPE": return ShapeFn(args);
                case "MERGE":
                    {
                        N(3);
                        var ta = A(0); var fa = A(1); var ma = A(2);
                        if (!ma.T.IsLog || Cs(ma.T) != "bool") throw Err("the MASK of MERGE must be LOGICAL");
                        Ty mt;
                        if (ta.T.IsNum && fa.T.IsNum) mt = Fold.Arith(ta.T, fa.T);
                        else if (ta.T.IsLog && fa.T.IsLog && Cs(ta.T) == Cs(fa.T)) mt = ta.T;
                        else throw Err("MERGE needs two numbers or two LOGICAL values (CHARACTER and derived types aren't supported)");
                        return new X("(" + Strip(ma.C) + " ? " + Paren(Conv(ta, mt)) + " : " + Paren(Conv(fa, mt)) + ")", mt);
                    }
                case "PACK": return Pack(args);
                case "UNPACK": return Unpack(args);
                case "ALLOCATED": case "SIZE": case "LBOUND": case "UBOUND": return ArrayIntrinsic(name, args);

                // ---- character ----
                case "LEN_TRIM": { N(1); var x = A(0); if (!x.T.IsChar) throw Err("LEN_TRIM needs CHARACTER"); return new X("__F.LenTrim(" + Strip(x.C) + ")", Ty.Int); }
                case "TRIM": { N(1); var x = A(0); if (!x.T.IsChar) throw Err("TRIM needs CHARACTER"); return new X("__F.Trim(" + Strip(x.C) + ")", Ty.Chr(0)); }
                case "ADJUSTL": { N(1); var x = A(0); if (!x.T.IsChar) throw Err("ADJUSTL needs CHARACTER"); return new X("__F.Adjustl(" + Strip(x.C) + ")", x.T); }
                case "LEN": { N(1); var x = A(0); if (!x.T.IsChar) throw Err("LEN needs CHARACTER"); return new X(Paren(x.C) + ".Len", Ty.Int); }
                case "INDEX": { N(2); var a = A(0); var b = A(1); if (!a.T.IsChar || !b.T.IsChar) throw Err("INDEX needs CHARACTER"); return new X("__F.Index(" + Strip(a.C) + ", " + Strip(b.C) + ")", Ty.Int); }
                case "LGE": case "LGT": case "LLE": case "LLT":
                    {
                        N(2); var a = A(0); var b = A(1);
                        if (!a.T.IsChar || !b.T.IsChar) throw Err(name + " needs CHARACTER");
                        string f = name switch { "LGE" => "Lge", "LGT" => "Lgt", "LLE" => "Lle", _ => "Llt" };
                        return new X("__F." + f + "(" + Strip(a.C) + ", " + Strip(b.C) + ")", Ty.Log);
                    }

                // ---- bit functions (MIL-STD-1753) ----
                case "IAND": case "IOR": case "IEOR":
                    {
                        N(2);
                        var a = A(0); var b = A(1);
                        if (!a.T.IsInt || !b.T.IsInt) throw Err(name + " needs INTEGER arguments");
                        var t = BitT(a.T, b.T);
                        string op = name == "IAND" ? " & " : name == "IOR" ? " | " : " ^ ";
                        return new X("(" + Paren(Conv(a, t)) + op + Paren(Conv(b, t)) + ")", t);
                    }
                case "NOT":
                    {
                        N(1); var a = A(0);
                        if (!a.T.IsInt) throw Err("NOT needs an INTEGER argument");
                        var t = BitT(a.T, a.T);
                        return new X("(~" + Paren(Conv(a, t)) + ")", t);
                    }
                case "ISHFT": case "ISHFTC": case "IBITS": case "IBSET": case "IBCLR": case "BTEST":
                    {
                        bool three = name is "ISHFTC" or "IBITS";
                        if (name == "ISHFTC" && args.Count == 2) { }
                        else N(three ? 3 : 2);
                        var a = A(0);
                        if (!a.T.IsInt) throw Err(name + " needs an INTEGER first argument");
                        var t = BitT(a.T, a.T);
                        var rest = new List<string>();
                        for (int i = 1; i < args.Count; i++)
                        {
                            var y = A(i);
                            if (!y.T.IsInt) throw Err(name + " needs INTEGER arguments");
                            rest.Add(Strip(Conv(y, Ty.Int)));
                        }
                        string f = name switch { "ISHFT" => "Ishft", "ISHFTC" => "Ishftc", "IBITS" => "Ibits", "IBSET" => "Ibset", "IBCLR" => "Ibclr", _ => "Btest" };
                        return new X("__F." + f + "(" + Strip(Conv(a, t)) + ", " + string.Join(", ", rest) + ")", name == "BTEST" ? Ty.Log : t);
                    }

                // ---- extensions ----
                case "TIME": { N(0); return new X("__F.Time()", Ty.Int); }
                case "SYSTEM": { N(1); var x = A(0); if (!x.T.IsChar) throw Err("SYSTEM needs CHARACTER"); return new X("__F.Shell(" + Strip(x.C) + ")", Ty.Int); }
                case "IARGC": { N(0); return new X("__F.Iargc()", Ty.Int); }
            }
            return null;

            Ty BitT(Ty a, Ty b) => a.B == BT.Int8 || b.B == BT.Int8 ? a.B == BT.Int8 ? a : b : Ty.Int;

            void RealArg(X x) { if (!x.T.IsReal) throw Err(name + " needs a REAL argument"); }

            X Two(string f)
            {
                N(2);
                var a = Arg(0); var b = Arg(1);
                if (!a.T.IsNum || !b.T.IsNum || a.T.IsCplx || b.T.IsCplx) throw Err(name + " needs INTEGER or REAL arguments");
                var t = Fold.Arith(a.T, b.T);
                if (t.B == BT.Int8) t = Ty.Int;
                return new X("__F." + f + "(" + Strip(Conv(a, t)) + ", " + Strip(Conv(b, t)) + ")", t);
            }

            X Math1(string f, bool complexOk)
            {
                N(1);
                var x = Arg(0);
                if (!x.T.IsNum) throw Err(name + " needs a number");
                if (x.T.IsCplx && !complexOk) throw Err(name + " of COMPLEX isn't available");
                if (x.T.IsInt) x = new X(Conv(x, Ty.Real), Ty.Real);
                return new X("__F." + f + "(" + Strip(x.C) + ")", x.T);
            }
        }
    }
}
