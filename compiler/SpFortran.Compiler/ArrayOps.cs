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

        static readonly HashSet<string> Reducers = new() { "SUM", "PRODUCT", "MAXVAL", "MINVAL", "COUNT", "ANY", "ALL" };

        /// <summary>An array in an expression: a whole array, a section of one, or an array constructor.</summary>
        sealed class AShape
        {
            public Sym S;          // null for a constructor
            public bool Sect;
            public string Name;
            public string Count;   // number of elements, as C# code
            public int C = -1;     // ... and as a number, when known
        }

        /// <summary>The arrays an expression is made of (not counting those inside SUM and the like).</summary>
        void ArrayRefs(Expr e, List<AShape> refs)
        {
            switch (e)
            {
                case Binary b: ArrayRefs(b.A, refs); ArrayRefs(b.B, refs); break;
                case Unary un: ArrayRefs(un.X, refs); break;
                case ArrayCtor ac:
                    refs.Add(new AShape { Name = "an array constructor", Count = ac.Items.Count.ToString(CultureInfo.InvariantCulture), C = ac.Items.Count });
                    break;
                case NameRef r:
                    {
                        if (r.Next != null) return;
                        u.Syms.TryGetValue(r.Name, out var s);
                        if (s != null && s.IsArray)
                        {
                            if (s.IsParam) return;
                            if (IsSectionRef(r, s))
                            {
                                var si = Analyze(r, s);
                                refs.Add(new AShape { S = s, Sect = true, Name = s.Name + " section", Count = si.Count, C = si.C });
                            }
                            else if (r.Args == null && !r.HasSub)
                                refs.Add(new AShape { S = s, Name = s.Name, Count = CountCode(s), C = Count(s) });
                            return;
                        }
                        if (r.Args == null) return;
                        if (s != null && s.StmtFunc != null) return;
                        if (Reducers.Contains(r.Name) && s == null && !byName.ContainsKey(r.Name))
                        {
                            var di = ReduceDimInfo(r.Name, r.Args);
                            if (di != null) refs.Add(new AShape { Name = "the result of " + r.Name, Count = di.Value.count, C = di.Value.c });
                            return;
                        }
                        if ((r.Name == "MAXLOC" || r.Name == "MINLOC") && s == null && !byName.ContainsKey(r.Name))
                        {
                            var li = LocInfo(r.Name, r.Args);
                            if (!li.scalar) refs.Add(new AShape { Name = "the result of " + r.Name, Count = li.ext.Count.ToString(CultureInfo.InvariantCulture), C = li.ext.Count });
                            return;
                        }
                        if (r.Name == "SHAPE" && s == null && !byName.ContainsKey("SHAPE"))
                        {
                            if (r.Args.Count != 1) throw Err("SHAPE takes 1 argument");
                            int rk = ExtentsOf("SHAPE", r.Args[0]).Count;
                            refs.Add(new AShape { Name = "the result of SHAPE", Count = rk.ToString(CultureInfo.InvariantCulture), C = rk });
                            return;
                        }
                        if ((r.Name == "CSHIFT" || r.Name == "EOSHIFT") && s == null && !byName.ContainsKey(r.Name))
                        {
                            var ci = CshiftInfo(r.Args, r.Name);
                            refs.Add(new AShape { Name = "the result of " + r.Name, Count = ci.count, C = ci.c });
                            return;
                        }
                        if (r.Name == "UNPACK" && s == null && !byName.ContainsKey("UNPACK"))
                        {
                            // the result has the shape of the MASK
                            if (r.Args.Count != 3) throw Err("UNPACK takes VECTOR, MASK and FIELD");
                            var mr = new List<AShape>();
                            ArrayRefs(r.Args[1], mr);
                            if (mr.Count == 0) throw Err("the MASK of UNPACK must be a LOGICAL array");
                            refs.Add(new AShape { Name = "the result of UNPACK", Count = Shape(mr, out _), C = mr[0].C });
                            return;
                        }
                        if (r.Name == "PACK" && s == null && !byName.ContainsKey("PACK"))
                        {
                            // the size of the result is only known when the statement runs: it is kept in a variable that PACK fills in
                            if (r.Args.Count < 2 || r.Args.Count > 3) throw Err("PACK takes ARRAY, MASK and optionally VECTOR");
                            string pn = PackN(r.Args);
                            refs.Add(new AShape { Name = "the result of PACK", Count = pn });
                            return;
                        }
                        if (r.Name == "SPREAD" && s == null && !byName.ContainsKey("SPREAD"))
                        {
                            var sp = SpreadInfo(r.Args);
                            refs.Add(new AShape { Name = "the result of SPREAD", Count = sp.count, C = sp.c });
                            return;
                        }
                        if (r.Name == "RESHAPE" && s == null && !byName.ContainsKey("RESHAPE"))
                        {
                            int rc = ReshapeCount(r.Args);
                            refs.Add(new AShape { Name = "the result of RESHAPE", Count = rc.ToString(CultureInfo.InvariantCulture), C = rc });
                            return;
                        }
                        if (r.Name == "TRANSPOSE" && s == null && !byName.ContainsKey("TRANSPOSE"))
                        {
                            var (_, n1, n2) = TransposeOperand(r.Args);
                            int c1 = int.TryParse(n1, out int i1) && int.TryParse(n2, out int i2) ? i1 * i2 : -1;
                            refs.Add(new AShape { Name = "the result of TRANSPOSE", Count = c1 >= 0 ? c1.ToString(CultureInfo.InvariantCulture) : "(" + n1 + " * " + n2 + ")", C = c1 });
                            return;
                        }
                        if (r.Name == "MATMUL" && s == null && !byName.ContainsKey("MATMUL"))
                        {
                            var (_, _, ext) = MatmulOperands(r.Args);
                            refs.Add(new AShape { Name = "the result of MATMUL", Count = ext.count, C = ext.c });
                            return;
                        }
                        if (NotElemental.Contains(r.Name) && !byName.ContainsKey(r.Name)) return;
                        if (byName.TryGetValue(r.Name, out var cu) && cu.Kind == "FUNCTION") return;
                        foreach (var a in r.Args) ArrayRefs(a, refs);
                        break;
                    }
            }
        }

        bool IsArrayExpr(Expr e)
        {
            var refs = new List<AShape>();
            ArrayRefs(e, refs);
            return refs.Count > 0;
        }

        /// <summary>The size of the arrays in an expression, as C# code, after checking they all have the same size.
        /// check is what must run first to check it when it is only known at run time.</summary>
        string Shape(List<AShape> refs, out string check)
        {
            var first = refs[0];
            check = "";
            for (int i = 1; i < refs.Count; i++)
            {
                var r = refs[i];
                if (first.C >= 0 && r.C >= 0)
                {
                    if (r.C != first.C) throw Err(first.Name + " and " + r.Name + " have different sizes (" + first.C + " and " + r.C + ")");
                }
                else check += "FOps.Conform(" + first.Count + ", " + r.Count + "); ";
            }
            return first.Count;
        }

        // ---------------- sections ----------------

        static bool IsSectionRef(NameRef r, Sym s) =>
            s != null && s.IsArray && r.Next == null && ((r.Args == null && r.HasSub) || (r.Args != null && r.Args.Any(a => a is Range)));

        sealed class SectInfo
        {
            public List<Expr> Args;
            public List<(int dim, string lo, string step, string ext)> Ranges = new();
            public string Count; public int C;
        }

        string UpperCode(Sym s, int i) => "(" + LoCode(s, i) + " + " + ExtOf(s, i) + " - 1)";

        SectInfo Analyze(NameRef r, Sym s)
        {
            var args = r.Args ?? new List<Expr> { new Range { Lo = r.Lo, Hi = r.Hi } };
            if (args.Count != s.Dims.Count) throw Err(s.Name + " has " + s.Dims.Count + " dimension" + (s.Dims.Count == 1 ? "" : "s") + ", not " + args.Count);
            var si = new SectInfo { Args = args };
            var save = elemIdx;
            elemIdx = null;
            try
            {
                for (int i = 0; i < args.Count; i++)
                {
                    if (args[i] is not Range g) continue;
                    string lo = g.Lo == null ? LoCode(s, i) : Strip(Conv(Expr(g.Lo), Ty.Int));
                    string hi = g.Hi == null ? UpperCode(s, i) : Strip(Conv(Expr(g.Hi), Ty.Int));
                    string st = g.Step == null ? "1" : Strip(Conv(Expr(g.Step), Ty.Int));
                    string ext;
                    if (int.TryParse(lo, out int l) && int.TryParse(hi, out int h) && int.TryParse(st, out int d))
                    {
                        if (d == 0) throw Err("the step of a section can't be 0");
                        ext = Math.Max(0, (h - l + d) / d).ToString(CultureInfo.InvariantCulture);
                    }
                    else ext = "Math.Max(0, (" + Paren(hi) + " - " + Paren(lo) + " + " + Paren(st) + ") / " + Paren(st) + ")";
                    si.Ranges.Add((i, lo, st, ext));
                }
            }
            finally { elemIdx = save; }
            si.C = 1;
            foreach (var rg in si.Ranges)
                if (si.C >= 0 && int.TryParse(rg.ext, out int n)) si.C *= n; else si.C = -1;
            si.Count = si.C >= 0 ? si.C.ToString(CultureInfo.InvariantCulture) : string.Join(" * ", si.Ranges.Select(q => Paren(q.ext)));
            return si;
        }

        /// <summary>Element number elemIdx of a section: the subscripts of the underlying array are worked out from it.</summary>
        string SectionIndex(NameRef r, Sym s)
        {
            var si = Analyze(r, s);
            var subs = new List<Expr>(si.Args);
            string k = elemIdx;
            for (int j = 0; j < si.Ranges.Count; j++)
            {
                var (dim, lo, st, ext) = si.Ranges[j];
                string div = j == 0 ? null : string.Join(" * ", si.Ranges.Take(j).Select(q => Paren(q.ext)));
                string pos = j == 0 ? (si.Ranges.Count == 1 ? k : k + " % " + Paren(ext))
                           : j == si.Ranges.Count - 1 ? k + " / " + Paren(div)
                           : k + " / " + Paren(div) + " % " + Paren(ext);
                string code = "(" + Paren(lo) + " + " + pos + " * " + Paren(st) + ")";
                subs[dim] = new RawExpr { Code = code, T = Ty.Int };
            }
            return Index(s, subs);
        }

        /// <summary>A(2:4), A(:,1) ... as one element of the section: only where a whole array may be used.</summary>
        X SectionElem(NameRef r, Sym s)
        {
            if (elemIdx == null) throw Err("the section of " + s.Name + " can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            s.Used = true;
            string idx = SectionIndex(r, s);
            if (s.T.IsDeriv) return new X(r.Name + ".Sub((" + idx + ") * " + TypeSize(s.T.TypeName) + ")", s.T);
            return new X(r.Name + "[" + idx + "]", s.T, !s.T.IsChar);
        }

        /// <summary>A section passed to an array argument: only a run of elements next to each other can be (the first dimension of the array).</summary>
        string SectionActual(NameRef r, Sym s, string what)
        {
            var si = Analyze(r, s);
            if (si.Ranges.Count != 1 || si.Ranges[0].dim != 0 || si.Ranges[0].step != "1")
                throw Err(what + ": only a section of consecutive elements can be passed (A(2:5) or A(:,J)); copy the others into an array first");
            var subs = new List<Expr>(si.Args);
            subs[0] = new RawExpr { Code = si.Ranges[0].lo, T = Ty.Int };
            s.Used = true;
            string idx = Index(s, subs);
            if (PlainArray(s)) return "new FArr<" + Cs(s.T) + ">(" + r.Name + ", " + idx + ")";
            return r.Name + ".At(" + idx + ")";
        }

        // ---------------- assignment ----------------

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

        /// <summary>Where a temporary array of elements of type t goes: the code that makes it, and the code of element idx.</summary>
        void TempElems(Ty t, string n, string idx, out string make, out string elem)
        {
            if (t.IsDeriv)
            {
                int sz = TypeSize(t.TypeName);
                string tmp = Temp("FRec", "__a");
                make = tmp + " = FRec.New(" + n + " * " + sz + "); ";
                elem = tmp + ".Sub(" + idx + " * " + sz + ")";
            }
            else if (t.IsChar)
            {
                string tmp = Temp("FChars", "__a");
                make = tmp + " = FChars.New(" + n + ", " + t.Len + "); ";
                elem = tmp + "[" + idx + "]";
            }
            else
            {
                string tmp = Temp(Cs(t) + "[]", "__a");
                make = tmp + " = new " + Cs(t) + "[" + n + "]; ";
                elem = tmp + "[" + idx + "]";
            }
        }

        /// <summary>A = expression, where A is a whole array or a section: a loop over the elements
        /// (under WHERE, only the elements where the mask is true).</summary>
        string ArrayAssign(NameRef lhs, Sym ls, Expr rhs, Func<string, string> maskAt = null, AShape maskShape = null)
        {
            var refs = new List<AShape>();
            ArrayRefs(lhs, refs);
            int lhsCount = refs.Count;
            ArrayRefs(rhs, refs);
            if (maskShape != null) refs.Add(maskShape);
            string n = Shape(refs, out string check);
            ls.Used = true;
            string k = Temp("int", "__k");
            string Guard(string code) => maskAt == null ? code : "if (" + maskAt(k) + ") { " + code + " }";
            // A(2:5) = A(1:4): the right side is worked out in full before anything is stored
            bool alias = refs.Skip(lhsCount).Any(q => q.S == ls && (q.Sect || refs[0].Sect));
            var save = elemIdx;
            try
            {
                if (alias)
                {
                    TempElems(ls.T, n, k, out string make, out string elem);
                    elemIdx = k;
                    string first = make + "for (" + k + " = 0; " + k + " < " + n + "; " + k + "++) { "
                        + Guard(Assign(new RawExpr { Code = elem, T = ls.T, Ref = !ls.T.IsChar && !ls.T.IsDeriv }, rhs)) + " } ";
                    string back = Guard(Assign(lhs, new RawExpr { Code = elem, T = ls.T }));
                    return check + first + "for (" + k + " = 0; " + k + " < " + n + "; " + k + "++) { " + back + " }";
                }
                elemIdx = k;
                string body = Guard(Assign(lhs, rhs));
                return check + "for (" + k + " = 0; " + k + " < " + n + "; " + k + "++) { " + body + " }";
            }
            finally { elemIdx = save; }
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
            var refs = new List<AShape>();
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

        /// <summary>The two arrays of MATMUL(A, B) and the size of the result (A is n by k or k, B is k by m or k).</summary>
        (Sym a, Sym b, (string count, int c, string n1, string n2, string k1, string k2, string m1, string m2) ext) MatmulOperands(List<Expr> args)
        {
            if (args.Count != 2) throw Err("MATMUL takes 2 arguments");
            Sym[] op = new Sym[2];
            for (int i = 0; i < 2; i++)
            {
                if (args[i] is not NameRef r || r.Args != null || r.HasSub || r.Next != null || !u.Syms.TryGetValue(r.Name, out var s) || !s.IsArray || s.IsParam)
                    throw Err("the arguments of MATMUL must be whole arrays (copy a section or an expression into an array first)");
                if (s.Dims.Count > 2) throw Err("MATMUL needs arrays of one or two dimensions, but " + s.Name + " has " + s.Dims.Count);
                if (!s.T.IsNum || s.T.IsCplx) throw Err("MATMUL needs numeric arrays (not COMPLEX)");
                op[i] = s;
            }
            Sym a = op[0], b = op[1];
            if (a.T.B != b.T.B) throw Err("MATMUL needs two arrays of the same type, but " + a.Name + " is " + a.T + " and " + b.Name + " is " + b.T);
            if (a.Dims.Count == 1 && b.Dims.Count == 1) throw Err("MATMUL needs at least one array with two dimensions (use DOT_PRODUCT for two vectors)");
            string n = a.Dims.Count == 2 ? ExtOf(a, 0) : null, k = a.Dims.Count == 2 ? ExtOf(a, 1) : ExtOf(a, 0);
            string kb = ExtOf(b, 0), m = b.Dims.Count == 2 ? ExtOf(b, 1) : null;
            if (int.TryParse(k, out int ki) && int.TryParse(kb, out int kbi) && ki != kbi)
                throw Err("MATMUL: " + a.Name + " has " + ki + " columns but " + b.Name + " has " + kbi + " rows");
            string count; int c = -1;
            string f = n ?? "1", g = m ?? "1";
            if (int.TryParse(f, out int fi) && int.TryParse(g, out int gi)) { c = fi * gi; count = c.ToString(CultureInfo.InvariantCulture); }
            else count = n == null ? g : m == null ? f : "(" + f + " * " + g + ")";
            return (a, b, (count, c, n, null, k, kb, m, null));
        }

        /// <summary>The extents RESHAPE(SOURCE, SHAPE [, PAD [, ORDER]]) makes: SHAPE must be a list of constants.</summary>
        List<int> ReshapeShape(List<Expr> args)
        {
            if (args.Count < 2 || args.Count > 4) throw Err("RESHAPE takes SOURCE, SHAPE and optionally PAD and ORDER");
            if (args[1] is not ArrayCtor sh || sh.Items.Count == 0) throw Err("the SHAPE of RESHAPE must be a list of constants such as [2, 3]");
            var l = new List<int>();
            foreach (var it in sh.Items)
            {
                var k = FoldExpr(it);
                if (k == null || !k.T.IsInt) throw Err("the SHAPE of RESHAPE must be a list of constants such as [2, 3]");
                if (k.I < 0) throw Err("the SHAPE of RESHAPE can't have a negative size");
                if (k.I > int.MaxValue) throw Err("the result of RESHAPE is too big");
                l.Add((int)k.I);
            }
            return l;
        }

        /// <summary>The ORDER of RESHAPE as a list of dimensions (from 1), or null if there is none.</summary>
        List<int> ReshapeOrder(List<Expr> args, int rank)
        {
            if (args.Count < 4 || args[3] is DefaultArg) return null;
            if (args[3] is not ArrayCtor oc) throw Err("the ORDER of RESHAPE must be a list of constants such as [2, 1]");
            var l = new List<int>();
            foreach (var it in oc.Items)
            {
                var k = FoldExpr(it);
                if (k == null || !k.T.IsInt) throw Err("the ORDER of RESHAPE must be a list of constants such as [2, 1]");
                l.Add((int)k.I);
            }
            var sorted = new List<int>(l);
            sorted.Sort();
            bool ok = sorted.Count == rank;
            for (int i = 0; ok && i < rank; i++) if (sorted[i] != i + 1) ok = false;
            if (!ok) throw Err("the ORDER of RESHAPE must use each of 1 to " + rank + " once (the SHAPE has " + rank + " dimension" + (rank == 1 ? "" : "s") + ")");
            return l;
        }

        /// <summary>The number of elements RESHAPE makes.</summary>
        int ReshapeCount(List<Expr> args)
        {
            var shape = ReshapeShape(args);
            ReshapeOrder(args, shape.Count);
            long c = 1;
            foreach (int e in shape) c *= e;
            if (c > int.MaxValue) throw Err("the result of RESHAPE is too big");
            return (int)c;
        }

        X Unpack(List<Expr> args)
        {
            if (elemIdx == null) throw Err("UNPACK can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            if (args.Count != 3) throw Err("UNPACK takes VECTOR, MASK and FIELD");
            var (va, vn, t) = ArrayOperand("UNPACK", args[0]);
            var (ma, mn, mt) = ArrayOperand("UNPACK", args[1]);
            if (!mt.IsLog || Cs(mt) != "bool") throw Err("the MASK of UNPACK must be a LOGICAL array");
            string fa, fn;
            if (IsArrayExpr(args[2]))
            {
                var (a2, n2, t2) = ArrayOperand("UNPACK", args[2]);
                if (t2.B != t.B) throw Err("the FIELD of UNPACK must have the same type as VECTOR");
                fa = a2; fn = n2;
            }
            else
            {
                var save = elemIdx;
                elemIdx = null;
                X x;
                try { x = Expr(args[2]); }
                finally { elemIdx = save; }
                if (x.T.IsChar || x.T.IsDeriv) throw Err("UNPACK of " + x.T + " values isn't supported");
                fa = "new " + Cs(t) + "[] { " + Strip(Conv(x, t)) + " }"; fn = "-1";
            }
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Unpack<").Append(Cs(t)).Append(">(").Append(va).Append(", ").Append(vn).Append(", ").Append(ma).Append(", ").Append(mn)
                  .Append(", ").Append(fa).Append(", ").Append(fn).Append("); ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        readonly Dictionary<List<Expr>, string> packSize = new();

        /// <summary>The variable that holds the size of a PACK result (made again if the unit is written a second time and the variable is gone).</summary>
        string PackN(List<Expr> args)
        {
            if (packSize.TryGetValue(args, out var n) && temps.Contains("int " + n + " = default;")) return n;
            return packSize[args] = Temp("int", "__pn");
        }

        X Pack(List<Expr> args)
        {
            if (elemIdx == null) throw Err("PACK can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            if (args.Count < 2 || args.Count > 3) throw Err("PACK takes ARRAY, MASK and optionally VECTOR");
            string pn = PackN(args);
            var (arr, n, t) = ArrayOperand("PACK", args[0]);
            var (ma, mn, mt) = ArrayOperand("PACK", args[1]);
            if (!mt.IsLog || Cs(mt) != "bool") throw Err("the MASK of PACK must be a LOGICAL array");
            string vec = "default", vn = "-1";
            if (args.Count == 3)
            {
                var (va, vcount, vt) = ArrayOperand("PACK", args[2]);
                if (vt.B != t.B) throw Err("the VECTOR of PACK must have the same type as ARRAY");
                vec = va; vn = vcount;
            }
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Pack<").Append(Cs(t)).Append(">(").Append(arr).Append(", ").Append(n).Append(", ").Append(ma).Append(", ").Append(mn)
                  .Append(", ").Append(vec).Append(", ").Append(vn).Append("); ").Append(pn).Append(" = ").Append(tmp).Append(".Length; ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        /// <summary>SPREAD(SOURCE, DIM, NCOPIES): SOURCE is a scalar or a whole array of one or two dimensions, DIM a constant.</summary>
        (Sym s, int dim, List<string> ext, string nc, string count, int c) SpreadInfo(List<Expr> args)
        {
            if (args.Count != 3) throw Err("SPREAD takes SOURCE, DIM and NCOPIES");
            var d = FoldExpr(args[1]);
            if (d == null || !d.T.IsInt) throw Err("the DIM of SPREAD must be a constant");
            Sym s = null;
            var ext = new List<string>();
            if (args[0] is NameRef r && r.Args == null && !r.HasSub && r.Next == null && u.Syms.TryGetValue(r.Name, out var ss) && ss.IsArray && !ss.IsParam)
            {
                s = ss;
                if (s.Dims.Count > 2) throw Err("SPREAD needs a scalar or an array of one or two dimensions, but " + s.Name + " has " + s.Dims.Count);
                for (int i = 0; i < s.Dims.Count; i++) ext.Add(ExtOf(s, i));
            }
            else
            {
                var rf = new List<AShape>();
                ArrayRefs(args[0], rf);
                if (rf.Count > 0)
                {
                    // an array expression (a constructor, A(1:3), 2 * V): taken as a vector
                    foreach (var q in rf)
                        if (q.S != null && q.S.Dims.Count != 1)
                            throw Err("the SOURCE of SPREAD must be a scalar, a one- or two-dimensional whole array, or a vector expression (copy " + q.Name + " into an array first)");
                    ext.Add(Shape(rf, out _));
                }
            }
            if (d.I < 1 || d.I > ext.Count + 1) throw Err("the DIM of SPREAD must be from 1 to " + (ext.Count + 1) + ", not " + d.I);
            string nc;
            var save = elemIdx;
            elemIdx = null;
            try { nc = Strip(Conv(Expr(args[2]), Ty.Int)); }
            finally { elemIdx = save; }
            nc = int.TryParse(nc, out int nci) ? Math.Max(0, nci).ToString(CultureInfo.InvariantCulture) : "Math.Max(0, " + nc + ")";
            int c = int.TryParse(nc, out int ncv) ? ncv : -1;
            var parts = new List<string>();
            foreach (var e in ext)
                if (int.TryParse(e, out int ev)) c = c < 0 ? -1 : c * ev; else { c = -1; }
            foreach (var e in ext) parts.Add(Paren(e));
            parts.Add(Paren(nc));
            string count = c >= 0 ? c.ToString(CultureInfo.InvariantCulture) : "(" + string.Join(" * ", parts) + ")";
            return (s, (int)d.I, ext, nc, count, c);
        }

        X Spread(List<Expr> args)
        {
            if (elemIdx == null) throw Err("SPREAD can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var sp = SpreadInfo(args);
            string src; Ty t;
            if (sp.s == null && IsArrayExpr(args[0]))
            {
                var (a0, n0, t0) = ArrayOperand("SPREAD", args[0]);
                if (n0 != sp.ext[0]) preBuf.Append("FOps.Conform(").Append(n0).Append(", ").Append(sp.ext[0]).Append("); ");
                src = a0; t = t0;
            }
            else if (sp.s != null)
            {
                if (sp.s.T.IsChar || sp.s.T.IsDeriv) throw Err("SPREAD of " + sp.s.T + " arrays isn't supported");
                sp.s.Used = true; src = sp.s.Name; t = sp.s.T;
            }
            else
            {
                var save = elemIdx;
                elemIdx = null;
                X x;
                try { x = Expr(args[0]); }
                finally { elemIdx = save; }
                if (x.T.IsChar || x.T.IsDeriv) throw Err("SPREAD of " + x.T + " values isn't supported");
                t = x.T;
                src = "new " + Cs(t) + "[] { " + Strip(Conv(x, t)) + " }";
            }
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Spread<").Append(Cs(t)).Append(">(").Append(src).Append(", new int[] { ").Append(string.Join(", ", sp.ext))
                  .Append(" }, ").Append(sp.dim.ToString(CultureInfo.InvariantCulture)).Append(", ").Append(sp.nc).Append("); ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        /// <summary>CSHIFT(ARRAY, SHIFT [, DIM]): ARRAY is a named array (any rank) or a vector expression, SHIFT a scalar, DIM a constant.</summary>
        (Sym s, List<string> ext, int dim, string count, int c) CshiftInfo(List<Expr> args, string fn = "CSHIFT")
        {
            int dimAt = fn == "CSHIFT" ? 2 : 3;
            if (args.Count < 2 || args.Count > dimAt + 1) throw Err(fn == "CSHIFT" ? "CSHIFT takes ARRAY, SHIFT and optionally DIM" : "EOSHIFT takes ARRAY, SHIFT and optionally BOUNDARY and DIM");
            var ext = new List<string>();
            Sym s = null;
            if (args[0] is NameRef r && r.Args == null && !r.HasSub && r.Next == null && u.Syms.TryGetValue(r.Name, out var ss) && ss.IsArray && !ss.IsParam)
            {
                s = ss;
                if (s.T.IsChar || s.T.IsDeriv) throw Err(fn + " of " + s.T + " arrays isn't supported");
                for (int i = 0; i < s.Dims.Count; i++) ext.Add(ExtOf(s, i));
            }
            else
            {
                var rf = new List<AShape>();
                ArrayRefs(args[0], rf);
                if (rf.Count == 0) throw Err("the ARRAY of " + fn + " must be an array");
                foreach (var q in rf)
                    if (q.S != null && q.S.Dims.Count != 1)
                        throw Err("the ARRAY of " + fn + " must be a whole array or a vector expression (copy " + q.Name + " into an array first)");
                ext.Add(Shape(rf, out _));
            }
            int dim = 1;
            if (args.Count == dimAt + 1)
            {
                var d = FoldExpr(args[dimAt]);
                if (d == null || !d.T.IsInt) throw Err("the DIM of " + fn + " must be a constant");
                dim = (int)d.I;
            }
            if (dim < 1 || dim > ext.Count) throw Err("the DIM of " + fn + " must be from 1 to " + ext.Count + ", not " + dim);
            int c = 1;
            foreach (var e in ext) { if (int.TryParse(e, out int ev) && c >= 0) c *= ev; else c = -1; }
            string count = c >= 0 ? c.ToString(CultureInfo.InvariantCulture) : "(" + string.Join(" * ", ext.ConvertAll(Paren)) + ")";
            return (s, ext, dim, count, c);
        }

        X Cshift(List<Expr> args)
        {
            if (elemIdx == null) throw Err("CSHIFT can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var ci = CshiftInfo(args);
            string src; Ty t;
            if (ci.s != null) { ci.s.Used = true; src = ci.s.Name; t = ci.s.T; }
            else
            {
                var (a0, n0, t0) = ArrayOperand("CSHIFT", args[0]);
                if (t0.IsChar || t0.IsDeriv) throw Err("CSHIFT of " + t0 + " arrays isn't supported");
                src = a0; t = t0;
            }
            if (IsArrayExpr(args[1])) throw Err("the SHIFT of CSHIFT must be a single value (an array of shifts isn't supported)");
            string sh;
            var save = elemIdx;
            elemIdx = null;
            try { sh = Strip(Conv(Expr(args[1]), Ty.Int)); }
            finally { elemIdx = save; }
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Cshift<").Append(Cs(t)).Append(">(").Append(src).Append(", new int[] { ").Append(string.Join(", ", ci.ext))
                  .Append(" }, ").Append(ci.dim.ToString(CultureInfo.InvariantCulture)).Append(", ").Append(sh).Append("); ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        X Eoshift(List<Expr> args)
        {
            if (elemIdx == null) throw Err("EOSHIFT can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var ci = CshiftInfo(args, "EOSHIFT");
            string src; Ty t;
            if (ci.s != null) { ci.s.Used = true; src = ci.s.Name; t = ci.s.T; }
            else
            {
                var (a0, n0, t0) = ArrayOperand("EOSHIFT", args[0]);
                if (t0.IsChar || t0.IsDeriv) throw Err("EOSHIFT of " + t0 + " arrays isn't supported");
                src = a0; t = t0;
            }
            if (IsArrayExpr(args[1])) throw Err("the SHIFT of EOSHIFT must be a single value (an array of shifts isn't supported)");
            if (args.Count > 2 && args[2] is not DefaultArg && IsArrayExpr(args[2])) throw Err("the BOUNDARY of EOSHIFT must be a single value (an array of boundary values isn't supported)");
            string sh, bd = "default";
            var save = elemIdx;
            elemIdx = null;
            try
            {
                sh = Strip(Conv(Expr(args[1]), Ty.Int));
                if (args.Count > 2 && args[2] is not DefaultArg) bd = Strip(Conv(Expr(args[2]), t));
            }
            finally { elemIdx = save; }
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Eoshift<").Append(Cs(t)).Append(">(").Append(src).Append(", new int[] { ").Append(string.Join(", ", ci.ext))
                  .Append(" }, ").Append(ci.dim.ToString(CultureInfo.InvariantCulture)).Append(", ").Append(sh).Append(", ").Append(bd).Append("); ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        X Reshape(List<Expr> args)
        {
            if (elemIdx == null) throw Err("RESHAPE can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            int c = ReshapeCount(args);
            var (arr, n, t) = ArrayOperand("RESHAPE", args[0]);
            string pad = "default", padn = "0";
            if (args.Count >= 3 && args[2] is not DefaultArg)
            {
                var (pa, pn, pt) = ArrayOperand("RESHAPE", args[2]);
                if (pt.B != t.B) throw Err("the PAD of RESHAPE must have the same type as SOURCE");
                pad = pa; padn = pn;
            }
            else if (int.TryParse(n, out int ni) && ni < c) throw Err("RESHAPE: SOURCE has " + ni + " elements but the result needs " + c + " (give a PAD)");
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Reshape<").Append(Cs(t)).Append(">(").Append(arr).Append(", ").Append(n).Append(", ").Append(c.ToString(CultureInfo.InvariantCulture))
                  .Append(", ").Append(pad).Append(", ").Append(padn).Append("); ");
            var shape = ReshapeShape(args);
            var order = ReshapeOrder(args, shape.Count);
            if (order != null && shape.Count > 1)
                preBuf.Append(tmp).Append(" = FOps.Permute<").Append(Cs(t)).Append(">(").Append(tmp).Append(", new int[] { ").Append(string.Join(", ", shape))
                      .Append(" }, new int[] { ").Append(string.Join(", ", order)).Append(" }); ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        (Sym a, string n1, string n2) TransposeOperand(List<Expr> args)
        {
            if (args.Count != 1) throw Err("TRANSPOSE takes 1 argument");
            if (args[0] is not NameRef r || r.Args != null || r.HasSub || r.Next != null || !u.Syms.TryGetValue(r.Name, out var s) || !s.IsArray || s.IsParam)
                throw Err("the argument of TRANSPOSE must be a whole array (copy a section or an expression into an array first)");
            if (s.Dims.Count != 2) throw Err("TRANSPOSE needs a two-dimensional array, but " + s.Name + " has " + s.Dims.Count + " dimension" + (s.Dims.Count == 1 ? "" : "s"));
            if (s.T.IsChar || s.T.IsDeriv) throw Err("TRANSPOSE of " + s.T + " arrays isn't supported");
            return (s, ExtOf(s, 0), ExtOf(s, 1));
        }

        X Transpose(List<Expr> args)
        {
            if (elemIdx == null) throw Err("TRANSPOSE can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var (a, n1, n2) = TransposeOperand(args);
            a.Used = true;
            string tmp = Temp(Cs(a.T) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Transpose<").Append(Cs(a.T)).Append(">(").Append(a.Name).Append(", ").Append(n1).Append(", ").Append(n2).Append("); ");
            return new X(tmp + "[" + elemIdx + "]", a.T);
        }

        X Matmul(List<Expr> args)
        {
            if (elemIdx == null) throw Err("MATMUL can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var (a, b, e) = MatmulOperands(args);
            a.Used = true; b.Used = true;
            string tmp = Temp(Cs(a.T) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.Matmul<").Append(Cs(a.T)).Append(">(").Append(a.Name).Append(", ").Append(e.n1 ?? "-1").Append(", ").Append(e.k1)
                  .Append(", ").Append(b.Name).Append(", ").Append(e.k2).Append(", ").Append(e.m1 ?? "-1").Append("); ");
            return new X(tmp + "[" + elemIdx + "]", a.T);
        }

        /// <summary>The extents of the array an expression stands for: a named array's, or those of the first whole array of two or more dimensions in the expression, else a vector.</summary>
        List<string> ExtentsOf(string fn, Expr e)
        {
            var l = new List<string>();
            if (e is NameRef r && r.Args == null && !r.HasSub && r.Next == null && u.Syms.TryGetValue(r.Name, out var s) && s.IsArray && !s.IsParam)
            {
                for (int i = 0; i < s.Dims.Count; i++) l.Add(ExtOf(s, i));
                return l;
            }
            var rf = new List<AShape>();
            ArrayRefs(e, rf);
            if (rf.Count == 0) throw Err(fn + " needs an array");
            string cnt = Shape(rf, out _);
            foreach (var q in rf)
                if (q.S != null && !q.Sect && q.S.Dims.Count >= 2)
                {
                    for (int i = 0; i < q.S.Dims.Count; i++) l.Add(ExtOf(q.S, i));
                    return l;
                }
            l.Add(cnt);
            return l;
        }

        /// <summary>The arguments of SUM and the like in order: the array, DIM (or null) and MASK (or null). SUM(A, MASK) is told from SUM(A, DIM) by MASK being an array.</summary>
        (Expr arr, Expr dim, Expr mask) ReduceArgs(string name, List<Expr> args)
        {
            bool lg = name is "COUNT" or "ANY" or "ALL";
            if (args.Count == 0) throw Err(name + " needs an array");
            if (args.Count > (lg ? 2 : 3)) throw Err(name + " takes " + (lg ? "MASK and optionally DIM" : "ARRAY and optionally DIM and MASK"));
            Expr dim = args.Count > 1 && args[1] is not DefaultArg ? args[1] : null;
            Expr mask = !lg && args.Count > 2 && args[2] is not DefaultArg ? args[2] : null;
            if (!lg && args.Count == 2 && dim != null && IsArrayExpr(dim)) { mask = dim; dim = null; }
            return (args[0], dim, mask);
        }

        int ConstDim(string fn, Expr d, int rank)
        {
            var k = FoldExpr(d);
            if (k == null || !k.T.IsInt) throw Err("the DIM of " + fn + " must be a constant");
            if (k.I < 1 || k.I > rank) throw Err("the DIM of " + fn + " must be from 1 to " + rank + ", not " + k.I);
            return (int)k.I;
        }

        /// <summary>For SUM(A, DIM) and the like on an array of two or more dimensions (the result is an array): its extents, DIM and the size of the result. Null if the result is one number.</summary>
        (List<string> ext, int dim, string count, int c)? ReduceDimInfo(string name, List<Expr> args)
        {
            var (arr, dimE, _) = ReduceArgs(name, args);
            if (dimE == null) return null;
            var ext = ExtentsOf(name, arr);
            int dim = ConstDim(name, dimE, ext.Count);
            if (ext.Count == 1) return null;
            int c = 1;
            var parts = new List<string>();
            for (int i = 0; i < ext.Count; i++)
            {
                if (i == dim - 1) continue;
                if (int.TryParse(ext[i], out int ev) && c >= 0) c *= ev; else c = -1;
                parts.Add(Paren(ext[i]));
            }
            return (ext, dim, c >= 0 ? c.ToString(CultureInfo.InvariantCulture) : "(" + string.Join(" * ", parts) + ")", c);
        }

        X ReductionDim(string name, List<Expr> args, (List<string> ext, int dim, string count, int c) di)
        {
            if (elemIdx == null) throw Err(name + " with DIM= gives an array, so it can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            var (arr, _, maskE) = ReduceArgs(name, args);
            var (a, n, t) = ArrayOperand(name, arr);
            string ex = "new int[] { " + string.Join(", ", di.ext) + " }";
            string dm = di.dim.ToString(CultureInfo.InvariantCulture);
            if (name is "COUNT" or "ANY" or "ALL")
            {
                if (!t.IsLog || Cs(t) != "bool") throw Err(name + " needs a LOGICAL array");
                bool cnt = name == "COUNT";
                string tl = Temp(cnt ? "int[]" : "bool[]", "__a");
                preBuf.Append(tl).Append(" = ").Append(cnt ? "FOps.CountDim(" + a + ", " + ex + ", " + dm + ")" : "FOps.AnyAllDim(" + a + ", " + ex + ", " + dm + ", " + (name == "ALL" ? "true" : "false") + ")").Append("; ");
                return new X(tl + "[" + elemIdx + "]", cnt ? Ty.Int : Ty.Log);
            }
            if (!t.IsNum || t.IsCplx) throw Err(name + " needs a numeric array (not COMPLEX)");
            string ma = "default", mn = "-1";
            if (maskE != null)
            {
                var (m1, mn1, mt) = ArrayOperand(name, maskE);
                if (!mt.IsLog || Cs(mt) != "bool") throw Err("the MASK of " + name + " must be a LOGICAL array");
                ma = m1; mn = mn1;
            }
            int op = name == "SUM" ? 0 : name == "PRODUCT" ? 1 : name == "MAXVAL" ? 2 : 3;
            string tmp = Temp(Cs(t) + "[]", "__a");
            preBuf.Append(tmp).Append(" = FOps.ReduceDim<").Append(Cs(t)).Append(">(").Append(a).Append(", ").Append(ex).Append(", ").Append(dm).Append(", ")
                  .Append(op.ToString(CultureInfo.InvariantCulture)).Append(", ").Append(ma).Append(", ").Append(mn).Append("); ");
            return new X(tmp + "[" + elemIdx + "]", t);
        }

        (List<string> ext, Expr arr, Expr mask, bool scalar) LocInfo(string name, List<Expr> args)
        {
            var (arr, dimE, maskE) = ReduceArgs(name, args);
            var ext = ExtentsOf(name, arr);
            bool scalar = false;
            if (dimE != null)
            {
                ConstDim(name, dimE, ext.Count);
                if (ext.Count > 1) throw Err(name + " with DIM= on an array of more than one dimension isn't supported");
                scalar = true;
            }
            return (ext, arr, maskE, scalar);
        }

        /// <summary>MAXLOC and MINLOC: with DIM (a vector) the position as one number, otherwise a vector with one subscript per dimension.</summary>
        X Loc(string name, List<Expr> args)
        {
            var li = LocInfo(name, args);
            var (a, n, t) = ArrayOperand(name, li.arr);
            if (!t.IsNum || t.IsCplx) throw Err(name + " needs a numeric array (not COMPLEX)");
            string ma = "default", mn = "-1";
            if (li.mask != null)
            {
                var (m1, mn1, mt) = ArrayOperand(name, li.mask);
                if (!mt.IsLog || Cs(mt) != "bool") throw Err("the MASK of " + name + " must be a LOGICAL array");
                ma = m1; mn = mn1;
            }
            string call = "FOps.Loc<" + Cs(t) + ">(" + a + ", new int[] { " + string.Join(", ", li.ext) + " }, " + ma + ", " + mn + ", " + (name == "MAXLOC" ? "true" : "false") + ")";
            if (li.scalar)
            {
                if (elemIdx == null) return new X(call + "[0]", Ty.Int);
                string tv = Temp("int");
                preBuf.Append(tv).Append(" = ").Append(call).Append("[0]; ");
                return new X(tv, Ty.Int);
            }
            if (elemIdx == null) throw Err(name + " without DIM gives an array of positions: use " + name + "(A, 1) for the position of a vector as one number, or assign it to an array");
            string tmp = Temp("int[]", "__a");
            preBuf.Append(tmp).Append(" = ").Append(call).Append("; ");
            return new X(tmp + "[" + elemIdx + "]", Ty.Int);
        }

        X ShapeFn(List<Expr> args)
        {
            if (elemIdx == null) throw Err("SHAPE gives an array, so it can only be used where a whole array is: in an array assignment, in PRINT, or in SUM and the like");
            if (args.Count != 1) throw Err("SHAPE takes 1 argument");
            var ex = ExtentsOf("SHAPE", args[0]);
            string tmp = Temp("int[]", "__a");
            preBuf.Append(tmp).Append(" = new int[] { ").Append(string.Join(", ", ex)).Append(" }; ");
            return new X(tmp + "[" + elemIdx + "]", Ty.Int);
        }

        X Reduction(string name, List<Expr> args)
        {
            if (name != "DOT_PRODUCT")
            {
                var di = ReduceDimInfo(name, args);
                if (di != null) return ReductionDim(name, args, di.Value);
            }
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
            if (name == "DOT_PRODUCT")
            {
                if (args.Count > 2) throw Err("DOT_PRODUCT takes 2 arguments");
                if (args.Count != 2) throw Err("DOT_PRODUCT takes 2 arguments");
                var (a1, n1, t1) = ArrayOperand(name, args[0]);
                var (a2, n2, t2) = ArrayOperand(name, args[1]);
                if (!t1.IsNum || t1.IsCplx || t1.B != t2.B) throw Err("DOT_PRODUCT needs two arrays of the same numeric type (not COMPLEX)");
                if (n1 != n2) preBuf.Append("FOps.Conform(").Append(n1).Append(", ").Append(n2).Append("); ");
                return new X("FOps.Dot<" + Cs(t1) + ">(" + a1 + ", " + a2 + ", " + n1 + ")", t1);
            }
            var (arrE, dimE, maskE) = ReduceArgs(name, args);
            if (dimE != null) ConstDim(name, dimE, ExtentsOf(name, arrE).Count);
            var (arr, n, t) = ArrayOperand(name, arrE);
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
                    if (maskE != null)
                    {
                        var (ma, mn, mt) = ArrayOperand(name, maskE);
                        if (!mt.IsLog || Cs(mt) != "bool") throw Err("the MASK of " + name + " must be a LOGICAL array");
                        if (mn != n) preBuf.Append("FOps.Conform(").Append(n).Append(", ").Append(mn).Append("); ");
                        return new X("FOps." + f + "M<" + Cs(t) + ">(" + arr + ", " + ma + ", " + n + ")", t);
                    }
                    return new X("FOps." + f + "<" + Cs(t) + ">(" + arr + ", " + n + ")", t);
            }
        }
    }
}
