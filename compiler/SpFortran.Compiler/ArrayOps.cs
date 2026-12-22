using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        // ================================================================ whole-array expressions

        // While an array-valued expression is turned into code, elemIdx is the C# loop variable: every whole array
        // in it stands for its element number elemIdx (all the arrays have the same shape, so one linear index serves them all).
        string elemIdx;
        readonly StringBuilder preBuf = new();   // statements that must run before the statement being written

        static readonly HashSet<string> NotElemental = new()
        {
            "SUM", "PRODUCT", "MAXVAL", "MINVAL", "COUNT", "ANY", "ALL", "DOT_PRODUCT",
            "SIZE", "LBOUND", "UBOUND", "ALLOCATED",
        };

        /// <summary>The whole arrays an expression is made of (not counting those inside SUM and the like).</summary>
        void ArrayRefs(Expr e, List<Sym> refs)
        {
            switch (e)
            {
                case Binary b: ArrayRefs(b.A, refs); ArrayRefs(b.B, refs); break;
                case Unary un: ArrayRefs(un.X, refs); break;
                case ArrayCtor ac:
                    refs.Add(new Sym { Name = "an array constructor", T = Ty.Int, Dims = new List<Dim> { new Dim { Lo = new Const { T = Ty.Int, I = 1 }, Hi = new Const { T = Ty.Int, I = ac.Items.Count } } } });
                    break;
                case NameRef r:
                    {
                        if (r.Next != null) return;
                        u.Syms.TryGetValue(r.Name, out var s);
                        if (s != null && s.IsArray)
                        {
                            if (r.Args == null && !r.HasSub && !s.IsParam) refs.Add(s);
                            return;
                        }
                        if (r.Args == null) return;
                        if (s != null && s.StmtFunc != null) return;
                        if (NotElemental.Contains(r.Name) && !byName.ContainsKey(r.Name)) return;
                        if (byName.TryGetValue(r.Name, out var cu) && cu.Kind == "FUNCTION") return;
                        foreach (var a in r.Args) ArrayRefs(a, refs);
                        break;
                    }
            }
        }

        bool IsArrayExpr(Expr e)
        {
            var refs = new List<Sym>();
            ArrayRefs(e, refs);
            return refs.Count > 0;
        }

        /// <summary>The size of the arrays in an expression, as C# code, after checking they all have the same size.
        /// Returns the code of the size, and what must run first to check it when it is only known at run time.</summary>
        string Shape(List<Sym> refs, out string check)
        {
            var first = refs[0];
            check = "";
            int c0 = Count(first);
            foreach (var r in refs.Skip(1))
            {
                int c = Count(r);
                if (c0 >= 0 && c >= 0)
                {
                    if (c != c0) throw Err("the arrays " + first.Name + " and " + r.Name + " have different sizes (" + c0 + " and " + c + ")");
                }
                else if (r != first) check += "FOps.Conform(" + CountCode(first) + ", " + CountCode(r) + "); ";
            }
            return CountCode(first);
        }

        X Constructor(ArrayCtor ac)
        {
            if (elemIdx == null) throw Err("an array constructor can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var save = elemIdx;
            elemIdx = null;
            var xs = new List<X>();
            try
            {
                foreach (var it in ac.Items)
                {
                    if (IsArrayExpr(it) || it is ArrayCtor) throw Err("the items of an array constructor must be single values");
                    xs.Add(Expr(it));
                }
            }
            finally { elemIdx = save; }
            Ty t = xs[0].T;
            if (t.IsChar || t.IsDeriv) throw Err("array constructors of " + t + " aren't supported");
            foreach (var x in xs)
            {
                if (x.T.IsLog != t.IsLog || x.T.IsChar || x.T.IsDeriv) throw Err("the items of an array constructor must all be numbers or all LOGICAL");
                if (!t.IsLog) t = Fold.Arith(t, x.T);
            }
            if (t.B == BT.Int1 || t.B == BT.Int2) t = Ty.Int;
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = new ").Append(Cs(t)).Append("[] { ").Append(string.Join(", ", xs.Select(x => Strip(Conv(x, t))))).Append(" }; ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        /// <summary>A = expression, where A is a whole array: a loop over the elements.</summary>
        string ArrayAssign(NameRef lhs, Sym ls, Expr rhs)
        {
            var refs = new List<Sym> { ls };
            ArrayRefs(rhs, refs);
            string n = Shape(refs, out string check);
            ls.Used = true;
            string k = Temp("int", "__k");
            string body;
            var save = elemIdx;
            elemIdx = k;
            try { body = Assign(lhs, rhs); }
            finally { elemIdx = save; }
            return check + "for (" + k + " = 0; " + k + " < " + n + "; " + k + "++) { " + body + " }";
        }

        /// <summary>An array expression as a C# array (for SUM and the like): a plain array is used as it is,
        /// anything else is worked out into a temporary array first.</summary>
        (string arr, string n, Ty t) ArrayOperand(string fn, Expr e)
        {
            if (e is NameRef r && r.Args == null && !r.HasSub && r.Next == null && u.Syms.TryGetValue(r.Name, out var s) && s.IsArray && !s.IsParam)
            {
                if (s.T.IsChar || s.T.IsDeriv) throw Err(fn + " needs numbers or LOGICAL values, not " + s.T);
                s.Used = true;
                return (r.Name, CountCode(s), s.T);
            }
            var refs = new List<Sym>();
            ArrayRefs(e, refs);
            if (refs.Count == 0) throw Err(fn + " needs an array");
            string n = Shape(refs, out string check);
            string k = Temp("int", "__k");
            var save = elemIdx;
            elemIdx = k;
            X x;
            try { x = Expr(e); }
            finally { elemIdx = save; }
            if (x.T.IsChar || x.T.IsDeriv) throw Err(fn + " needs numbers or LOGICAL values, not " + x.T);
            string tmp = Temp(Cs(x.T) + "[]", "__a");
            preBuf.Append(check).Append(tmp).Append(" = new ").Append(Cs(x.T)).Append('[').Append(n).Append("]; for (").Append(k).Append(" = 0; ").Append(k)
                  .Append(" < ").Append(n).Append("; ").Append(k).Append("++) ").Append(tmp).Append('[').Append(k).Append("] = ").Append(Strip(x.C)).Append("; ");
            return (tmp, n, x.T);
        }

        X Reduction(string name, List<Expr> args)
        {
            var saved = elemIdx;
            var x = Reduction1(name, args);
            if (saved == null) return x;
            // inside the loop of an array assignment: work the value out once, before the loop
            string t = Temp(Cs(x.T));
            preBuf.Append(t).Append(" = ").Append(Strip(x.C)).Append("; ");
            return new X(t, x.T);
        }

        X Reduction1(string name, List<Expr> args)
        {
            if (args.Count == 0) throw Err(name + " needs an array");
            if (args.Count > (name == "DOT_PRODUCT" ? 2 : 1)) throw Err(name + " with DIM= or MASK= isn't supported");
            if (name == "DOT_PRODUCT")
            {
                if (args.Count != 2) throw Err("DOT_PRODUCT takes 2 arguments");
                var (a1, n1, t1) = ArrayOperand(name, args[0]);
                var (a2, n2, t2) = ArrayOperand(name, args[1]);
                if (!t1.IsNum || t1.IsCplx || t1.B != t2.B) throw Err("DOT_PRODUCT needs two arrays of the same numeric type (not COMPLEX)");
                if (n1 != n2) preBuf.Append("FOps.Conform(").Append(n1).Append(", ").Append(n2).Append("); ");
                return new X("FOps.Dot<" + Cs(t1) + ">(" + a1 + ", " + a2 + ", " + n1 + ")", t1);
            }
            var (arr, n, t) = ArrayOperand(name, args[0]);
            switch (name)
            {
                case "COUNT": case "ANY": case "ALL":
                    if (!t.IsLog) throw Err(name + " needs a LOGICAL array");
                    string fn = name == "COUNT" ? "Count" : name == "ANY" ? "Any" : "All";
                    string cs = Cs(t);
                    if (cs != "bool") throw Err(name + " needs a LOGICAL array");
                    return new X("FOps." + fn + "(" + arr + ", " + n + ")", name == "COUNT" ? Ty.Int : Ty.Log);
                default:
                    if (!t.IsNum || t.IsCplx) throw Err(name + " needs a numeric array (not COMPLEX)");
                    string f = name == "SUM" ? "Sum" : name == "PRODUCT" ? "Product" : name == "MAXVAL" ? "MaxVal" : "MinVal";
                    return new X("FOps." + f + "<" + Cs(t) + ">(" + arr + ", " + n + ")", t);
            }
        }
    }
}
