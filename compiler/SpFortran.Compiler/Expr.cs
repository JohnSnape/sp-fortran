using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        // ================================================================ constants and conversions

        string ConstCode(Const c)
        {
            switch (c.T.B)
            {
                case BT.Int1: return "(sbyte)" + c.I.ToString(CultureInfo.InvariantCulture);
                case BT.Int2: return "(short)" + c.I.ToString(CultureInfo.InvariantCulture);
                case BT.Int4: return c.I.ToString(CultureInfo.InvariantCulture);
                case BT.Int8: return c.I.ToString(CultureInfo.InvariantCulture) + "L";
                case BT.Real4: return Fold.FloatLit((float)c.D);
                case BT.Real8: return Fold.DoubleLit(c.D);
                case BT.Cplx8: return "new C8(" + Fold.FloatLit((float)c.D) + ", " + Fold.FloatLit((float)c.Im) + ")";
                case BT.Cplx16: return "new C16(" + Fold.DoubleLit(c.D) + ", " + Fold.DoubleLit(c.Im) + ")";
                case BT.Log1: case BT.Log2: case BT.Log4: return c.L ? "true" : "false";
                case BT.Char: return "FStr.Lit(" + Fold.CsString(c.S) + ")";
                default: throw Err("bad constant");
            }
        }

        static bool Neg(string c) => c.StartsWith("-");

        /// <summary>Code for x converted to type t (Fortran assignment / mixed-mode rules).</summary>
        string Conv(X x, Ty t)
        {
            var f = x.T;
            string c = x.C;
            if (f.B == t.B) return c;
            if (t.IsLog || f.IsLog) { if (t.IsLog && f.IsLog) return c; throw Err("can't convert " + f + " to " + t); }
            if (t.IsChar || f.IsChar) throw Err("can't convert " + f + " to " + t);
            string p = Paren(c);
            switch (t.B)
            {
                case BT.Int1: return "(sbyte)" + (f.IsCplx ? p + ".Re" : p);
                case BT.Int2: return "(short)" + (f.IsCplx ? p + ".Re" : p);
                case BT.Int4:
                    if (f.B == BT.Int1 || f.B == BT.Int2) return c;
                    return "(int)" + (f.IsCplx ? p + ".Re" : p);
                case BT.Int8:
                    if (f.IsInt) return c;
                    return "(long)" + (f.IsCplx ? p + ".Re" : p);
                case BT.Real4:
                    if (f.B == BT.Cplx8) return p + ".Re";
                    if (f.B == BT.Cplx16) return "(float)" + p + ".Re";
                    return "(float)" + p;
                case BT.Real8:
                    if (f.IsCplx) return "(double)" + p + ".Re";
                    return "(double)" + p;
                case BT.Cplx8:
                    if (f.B == BT.Cplx16) return "(C8)" + p;
                    return "new C8((float)" + p + ", 0f)";
                case BT.Cplx16:
                    if (f.B == BT.Cplx8) return "(C16)" + p;
                    return "new C16((double)" + p + ", 0d)";
            }
            throw Err("can't convert " + f + " to " + t);
        }

        static string Paren(string c)
        {
            if (IsSimple(c)) return c;
            return "(" + c + ")";
        }

        static bool IsSimple(string c)
        {
            if (c.Length > 1 && c[0] == '(' && c[^1] == ')' && Balanced(c.Substring(1, c.Length - 2))) return true;
            foreach (char ch in c) if (!(char.IsLetterOrDigit(ch) || ch == '_' || ch == '.')) return false;
            return true;
        }

        // ================================================================ expressions

        X Expr(Expr e)
        {
            switch (e)
            {
                case Const c:
                    return new X(ConstCode(c), c.T.IsChar ? Ty.Chr(c.S.Length) : c.T);
                case Unary un:
                    {
                        if (un.Op == "()")
                        {
                            var x = Expr(un.X);
                            return new X("(" + Strip(x.C) + ")", x.T);
                        }
                        var a = Expr(un.X);
                        if (un.Op == "NOT")
                        {
                            if (!a.T.IsLog) throw Err(".NOT. needs a LOGICAL operand");
                            return new X("!" + Paren(a.C), Ty.Log);
                        }
                        if (!a.T.IsNum) throw Err("unary " + un.Op + " needs a number");
                        if (un.Op == "+") return a;
                        var rt = a.T.B == BT.Int1 || a.T.B == BT.Int2 ? Ty.Int : a.T;
                        return new X("(-" + Paren(a.C) + ")", rt);
                    }
                case Binary bi: return BinaryExpr(bi);
                case NameRef r: return Name(r);
                case Star: throw Err("unexpected *");
                case ArrayCtor ac: return Constructor(ac);
                case RawExpr rx: return new X(rx.Code, rx.T, rx.Ref);
                case Range: throw Err("a range (:) can only be a subscript of an array");
                case ImpliedDo: throw Err("an implied DO can only be in an I/O list or DATA (an array constructor doesn't take one yet)");
            }
            throw Err("unknown expression");
        }

        X BinaryExpr(Binary bi)
        {
            if (bi.Op == "CMPLX")
            {
                var re = Expr(bi.A); var im = Expr(bi.B);
                bool dbl = re.T.B == BT.Real8 || im.T.B == BT.Real8 || re.T.B == BT.Cplx16;
                return dbl ? new X("new C16(" + Conv(re, Ty.Dbl) + ", " + Conv(im, Ty.Dbl) + ")", Ty.DCplx)
                           : new X("new C8(" + Conv(re, Ty.Real) + ", " + Conv(im, Ty.Real) + ")", Ty.Cplx);
            }
            if (bi.Op == "//")
            {
                var parts = new List<string>();
                int len = 0;
                Flatten(bi, parts, ref len);
                return new X("__F.Cat(" + string.Join(", ", parts) + ")", Ty.Chr(len));
            }
            var a = Expr(bi.A);
            var b = Expr(bi.B);
            switch (bi.Op)
            {
                case "AND": case "OR": case "EQV": case "NEQV":
                    {
                        if (!a.T.IsLog || !b.T.IsLog) throw Err("." + bi.Op + ". needs LOGICAL operands");
                        string op = bi.Op switch { "AND" => " && ", "OR" => " || ", "EQV" => " == ", _ => " != " };
                        return new X("(" + a.C + op + b.C + ")", Ty.Log);
                    }
                case "EQ": case "NE": case "LT": case "LE": case "GT": case "GE":
                    {
                        string op = bi.Op switch { "EQ" => " == ", "NE" => " != ", "LT" => " < ", "LE" => " <= ", "GT" => " > ", _ => " >= " };
                        if (a.T.IsChar && b.T.IsChar) return new X("(__F.Cmp(" + Strip(a.C) + ", " + Strip(b.C) + ")" + op + "0)", Ty.Log);
                        if (a.T.IsLog && b.T.IsLog && (bi.Op == "EQ" || bi.Op == "NE")) return new X("(" + a.C + op + b.C + ")", Ty.Log);
                        if (!a.T.IsNum || !b.T.IsNum) throw Err("can't compare " + a.T + " with " + b.T);
                        var t = Fold.Arith(a.T, b.T);
                        if (t.IsCplx && bi.Op != "EQ" && bi.Op != "NE") throw Err("COMPLEX values can only be compared with .EQ. and .NE.");
                        return new X("(" + Conv(a, t) + op + Conv(b, t) + ")", Ty.Log);
                    }
                case "**": return Power(a, b, bi.B);
                case "+": case "-": case "*": case "/":
                    {
                        if (!a.T.IsNum || !b.T.IsNum) throw Err("arithmetic needs numbers, not " + (a.T.IsNum ? b.T : a.T));
                        var t = Fold.Arith(a.T, b.T);
                        string ca = ConvArith(a, t), cb = ConvArith(b, t);
                        if (Neg(cb)) cb = "(" + cb + ")";
                        return new X("(" + ca + " " + bi.Op + " " + cb + ")", t);
                    }
            }
            throw Err("unknown operator " + bi.Op);
        }

        /// <summary>Operand conversion for arithmetic: integer to REAL happens implicitly in C# with
        /// the same result, so only the conversions C# doesn't do are written out.</summary>
        string ConvArith(X x, Ty t)
        {
            if (x.T.B == t.B) return x.C;
            if (x.T.IsInt && (t.IsInt || t.IsReal)) return x.C;
            if (x.T.B == BT.Real4 && t.B == BT.Real8) return x.C;
            return Conv(x, t);
        }

        void Flatten(Expr e, List<string> parts, ref int len)
        {
            if (e is Binary b && b.Op == "//") { Flatten(b.A, parts, ref len); Flatten(b.B, parts, ref len); return; }
            var x = Expr(e);
            if (!x.T.IsChar) throw Err("// needs CHARACTER operands");
            parts.Add(Strip(x.C));
            len += Math.Max(x.T.Len, 0);
        }

        X Power(X a, X b, Expr bexpr)
        {
            if (!a.T.IsNum || !b.T.IsNum) throw Err("** needs numbers");
            var kc = FoldExpr(bexpr);
            if (b.T.IsInt)
            {
                var rt = a.T.B == BT.Int1 || a.T.B == BT.Int2 ? Ty.Int : a.T;
                string ac = Conv(a, rt);
                if (kc != null && kc.T.IsInt)
                {
                    long k = kc.I;
                    if (k == 1) return new X(ac, rt);
                    if (k == 0) return new X(ConstCode(Fold.Convert(new Const { T = Ty.Int, I = 1 }, rt)), rt);
                    if (k >= 2) return new X("__F.PowK(" + Strip(ac) + ", " + k + ")", rt);
                }
                return new X("__F.Pow(" + Strip(ac) + ", " + Strip(Conv(b, Ty.Int)) + ")", rt);
            }
            var t = Fold.Arith(a.T, b.T);
            if (t.IsCplx) throw Err("COMPLEX ** COMPLEX or REAL isn't supported yet");
            return new X("__F.Pow(" + Strip(Conv(a, t)) + ", " + Strip(Conv(b, t)) + ")", t);
        }

        // ================================================================ names

        X VarRef(string name, bool write)
        {
            var r = new NameRef { Name = name };
            var x = Name(r);
            if (write && !x.Ref) throw Err(name + " can't be assigned");
            return x;
        }

        X Name(NameRef r)
        {
            if (r.Name == "*") throw Err("unexpected *" + r.AltReturn);
            if (stmtFuncArgs != null && r.Args == null && stmtFuncArgs.TryGetValue(r.Name, out var sa))
                return r.HasSub ? Substring(sa, r) : sa;
            u.Syms.TryGetValue(r.Name, out var s);
            if (r.Next != null) return CompChain(r, s);
            if (s != null && s.T.IsDeriv && s.StmtFunc == null && !s.IsParam) return DerivBase(r, s);
            if (r.Args != null && types.ContainsKey(r.Name) && (s == null || !s.IsArray)) return Constructor(r);
            if (s != null && s.StmtFunc != null && r.Args != null) return StmtFuncCall(s, r);
            if (s != null && s.IsParam)
            {
                if (r.Args != null) throw Err(r.Name + " is a PARAMETER, not an array or function");
                s.Used = true;
                var px = new X(r.Name, s.T);
                return r.HasSub ? Substring(px, r) : px;
            }
            if (s != null && s.IsArray)
            {
                s.Used = true;
                if (IsSectionRef(r, s)) return SectionElem(r, s);
                if (r.Args == null)
                {
                    if (r.HasSub) throw Err("substring of a whole array");
                    if (elemIdx != null) return new X(r.Name + "[" + elemIdx + "]", s.T, !s.T.IsChar);
                    return new X(r.Name, s.T) { Ref = false };
                }
                var el = new X(r.Name + "[" + Index(s, r.Args) + "]", s.T, !s.T.IsChar);
                return r.HasSub ? Substring(el, r) : el;
            }
            bool isResult = u.Kind == "FUNCTION" && IsResultName(r.Name) && (r.Args == null);
            if (isResult && r.Name != u.ResultName)
            {
                // an ENTRY name in a function is the same result variable
                var rs = u.Get(u.ResultName);
                rs.Used = true;
                var rv = new X(u.ResultName, rs.T, !rs.T.IsChar);
                return r.HasSub ? Substring(rv, r) : rv;
            }
            if (r.Args != null && !isResult)
                return FunctionCall(r, s);
            if (s == null)
            {
                if (u.ImplicitNone || u.ImplicitType(r.Name).B == BT.None) throw Err(r.Name + " has no type (IMPLICIT NONE)");
                s = u.Get(r.Name);
            }
            if (s.External) throw Err(r.Name + " is EXTERNAL: passing procedures isn't supported yet");
            if (byName.TryGetValue(r.Name, out var other) && other != u && other.Kind == "FUNCTION" && !s.Typed && !s.IsDummy && s.Common == null)
                throw Err(r.Name + " is a function; call it with ( )");
            s.Used = true;
            var v = new X(r.Name, s.T, !s.T.IsChar);
            return r.HasSub ? Substring(v, r) : v;
        }

        bool IsResultName(string n) => n == u.ResultName || u.Entries.Any(e => e.Name == n);

        X Substring(X v, NameRef r)
        {
            if (!v.T.IsChar) throw Err(r.Name + " isn't CHARACTER, so it can't have a substring");
            string lo = r.Lo == null ? null : Strip(Conv(Expr(r.Lo), Ty.Int));
            string hi = r.Hi == null ? null : Strip(Conv(Expr(r.Hi), Ty.Int));
            int len = 0;
            var cl = FoldExpr(r.Lo); var ch = FoldExpr(r.Hi);
            if ((r.Lo == null || cl != null) && ch != null) len = (int)ch.I - (cl == null ? 1 : (int)cl.I) + 1;
            string code = hi == null ? Paren(v.C) + ".Sub(" + (lo ?? "1") + ")" : Paren(v.C) + ".Sub(" + (lo ?? "1") + ", " + hi + ")";
            return new X(code, Ty.Chr(len));
        }

        /// <summary>The 0-based linear index of A(s1, s2, ...): column major, first subscript fastest.</summary>
        string Index(Sym s, List<Expr> subs)
        {
            if (subs.Count != s.Dims.Count)
            {
                if (subs.Count == 1)
                {
                    // one subscript on a multi-dimensional array: old code uses it as a linear index
                    return Offset(Conv(Expr(subs[0]), Ty.Int), LoCode(s, 0));
                }
                throw Err(s.Name + " has " + s.Dims.Count + " dimension" + (s.Dims.Count == 1 ? "" : "s") + ", not " + subs.Count);
            }
            var terms = new List<string>();
            long constPart = 0;
            string stride = "1";
            long cstride = 1;
            bool constStride = true;
            for (int i = 0; i < subs.Count; i++)
            {
                var sc = FoldExpr(subs[i]);
                string lo = LoCode(s, i);
                bool constLo = s.Dims[i].Lo is Const;
                if (sc != null && sc.T.IsInt && constLo && constStride)
                    constPart += (sc.I - ((Const)s.Dims[i].Lo).I) * cstride;
                else
                {
                    string sub = Conv(Expr(subs[i]), Ty.Int);
                    string off = Offset(sub, lo);
                    terms.Add(stride == "1" ? off : Paren(off) + " * " + stride);
                }
                if (i < subs.Count - 1)
                {
                    string ext = ExtCode(s, i);
                    if (constStride && long.TryParse(ext, out long e)) { cstride *= e; stride = cstride.ToString(CultureInfo.InvariantCulture); }
                    else { constStride = false; stride = stride == "1" ? ext : stride + " * " + ext; }
                }
            }
            if (constPart != 0 || terms.Count == 0) terms.Add(constPart.ToString(CultureInfo.InvariantCulture));
            return string.Join(" + ", terms);
        }

        static string Offset(string sub, string lo)
        {
            if (lo == "0") return sub;
            if (lo == "1") return Paren(sub) + " - 1";
            if (lo.StartsWith("-")) return Paren(sub) + " + " + lo.Substring(1);
            return Paren(sub) + " - " + lo;
        }

        X StmtFuncCall(Sym s, NameRef r)
        {
            var f = s.StmtFunc;
            if (r.Args.Count != f.Args.Count) throw Err("statement function " + s.Name + " takes " + f.Args.Count + " arguments");
            // expand in place: each dummy becomes its (converted) actual argument
            var map = new Dictionary<string, X>();
            for (int i = 0; i < f.Args.Count; i++)
            {
                var a = Expr(r.Args[i]);
                var dt = u.Syms.TryGetValue(f.Args[i], out var ds) ? (ds.Typed ? ds.T : u.ImplicitType(f.Args[i])) : u.ImplicitType(f.Args[i]);
                map[f.Args[i]] = dt.IsChar ? a : new X("(" + Strip(Conv(a, dt)) + ")", dt);
            }
            var saved = stmtFuncArgs;
            stmtFuncArgs = map;
            X body;
            try { body = Expr(f.Body); }
            finally { stmtFuncArgs = saved; }
            s.Used = true;
            funcNames.Add(s.Name);
            if (s.T.IsChar) return body;
            return new X("(" + Strip(Conv(body, s.T)) + ")", s.T);
        }

        Dictionary<string, X> stmtFuncArgs;

        X FunctionCall(NameRef r, Sym s)
        {
            if (s != null && s.IsProcDummy)
            {
                var px = CallProcDummy(s, r.Args, true);
                return r.HasSub ? Substring(px, r) : px;
            }
            funcNames.Add(r.Name);
            bool external = s != null && s.External;
            if (byName.TryGetValue(r.Name, out var callee) && callee.Kind == "FUNCTION")
            {
                var ft = callee.FuncType;
                if (ft.IsChar && ft.Len < 0 && s != null && s.T.IsChar) ft = s.T;
                var x = new X(CallUser(callee, r.Args, out _), ft);
                return r.HasSub ? Substring(x, r) : x;
            }
            if (!external || (s != null && s.Intrinsic))
            {
                var ix = Intrinsic(r.Name, r.Args);
                if (ix != null) return r.HasSub ? Substring(ix, r) : ix;
            }
            if (byName.TryGetValue(r.Name, out callee)) throw Err(r.Name + " is a " + callee.Kind.ToLowerInvariant() + ", not a function");
            throw Err("function " + r.Name + " isn't in the files being compiled" + (s != null && s.Typed && !s.IsArray ? " (or " + r.Name + " should have been declared as an array)" : ""));
        }
    }
}
