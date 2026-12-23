using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        // ================================================================ WHERE

        /// <summary>The mask of a WHERE, worked out into a LOGICAL temporary array (always a copy: the body may change the mask's arrays).</summary>
        (string arr, AShape shape) MaskArray(Expr mask)
        {
            var refs = new List<AShape>();
            ArrayRefs(mask, refs);
            if (refs.Count == 0) throw Err("the mask of WHERE must be a LOGICAL array expression");
            string n = Shape(refs, out string check);
            string k = Temp("int", "__k");
            var save = elemIdx;
            elemIdx = k;
            X x;
            try { x = Expr(mask); }
            finally { elemIdx = save; }
            if (!x.T.IsLog) throw Err("the mask of WHERE must be LOGICAL");
            string tmp = Temp("bool[]", "__m");
            preBuf.Append(check).Append(tmp).Append(" = new bool[").Append(n).Append("]; for (").Append(k).Append(" = 0; ").Append(k).Append(" < ").Append(n)
                  .Append("; ").Append(k).Append("++) ").Append(tmp).Append('[').Append(k).Append("] = ").Append(Strip(x.C)).Append("; ");
            return (tmp, new AShape { Name = "the WHERE mask", Count = n, C = refs[0].C });
        }

        void WhereStmt(WhereBlock wb, string lab)
        {
            // every mask is worked out once, before any assignment
            preBuf.Clear();
            var masks = new List<(string arr, AShape shape)>();
            foreach (var arm in wb.Arms) masks.Add(MaskArray(arm.mask));
            Line(wb.Line, lab + preBuf.ToString().TrimEnd());
            preBuf.Clear();

            void Body(List<Stmt> body, Func<string, string> maskAt, AShape shape)
            {
                foreach (var st in body)
                {
                    curFile = st.File ?? curFile; curLine = st.Line;
                    if (st is not AssignStmt a) throw Err("only array assignments can be inside WHERE");
                    if (a.Lhs is not NameRef lr || lr.Next != null || !u.Syms.TryGetValue(lr.Name, out var ls) || !ls.IsArray || !((lr.Args == null && !lr.HasSub) || IsSectionRef(lr, ls)))
                        throw Err("an assignment inside WHERE must assign to a whole array or a section");
                    preBuf.Clear();
                    string code = ArrayAssign(lr, ls, a.Rhs, maskAt, shape);
                    Line(st.Line, (st.Label > 0 ? L(st.Label) + ": " : "") + preBuf.ToString() + code);
                    preBuf.Clear();
                }
            }

            for (int i = 0; i < wb.Arms.Count; i++)
            {
                int ii = i;
                string At(string k) => (ii == 0 ? "" : "!(" + string.Join(" || ", masks.Take(ii).Select(m => m.arr + "[" + k + "]")) + ") && ") + masks[ii].arr + "[" + k + "]";
                Body(wb.Arms[i].body, At, masks[i].shape);
            }
            if (wb.Else != null)
            {
                string At(string k) => "!(" + string.Join(" || ", masks.Select(m => m.arr + "[" + k + "]")) + ")";
                Body(wb.Else, At, masks[0].shape);
            }
        }

        // ================================================================ FORALL

        void ForallStmt(ForallBlock fb, string lab)
        {
            bool first = true;
            foreach (var st in fb.Body)
            {
                curFile = st.File ?? curFile; curLine = st.Line;
                if (st is not AssignStmt a) throw Err("only assignments can be inside FORALL");
                preBuf.Clear();
                string code = ForallAssign(fb, a);
                Line(st.Line, (first ? lab : "") + preBuf.ToString() + code);
                preBuf.Clear();
                first = false;
            }
            if (fb.Body.Count == 0 && lab.Length > 0) Line(fb.Line, lab + ";");
        }

        static bool Mentions(Expr e, string name)
        {
            bool found = false;
            AstWalk.Walk(e, o => { if (o is NameRef n && n.Name == name) found = true; });
            return found;
        }

        string ForallAssign(ForallBlock fb, AssignStmt a)
        {
            if (a.Lhs is not NameRef lr || lr.Args == null && lr.Next == null && u.Syms.TryGetValue(lr.Name, out var whole) && whole.IsArray)
                throw Err("the left side of an assignment in FORALL must be an array element, as in A(I) = ...");
            var sb = new StringBuilder();
            var sv = new List<(X v, string save)>();
            var info = new List<(X v, string lo, string st, string n, string c)>();
            var idxNames = new HashSet<string>(fb.Idx.Select(i => i.name));
            if (idxNames.Count != fb.Idx.Count) throw Err("two FORALL indices have the same name");
            foreach (var ix in fb.Idx)
            {
                if (!u.Syms.TryGetValue(ix.name, out var isy)) { isy = u.Get(ix.name); }
                var v = VarRef(ix.name, true);
                if (!v.T.IsInt) throw Err("the FORALL index " + ix.name + " must be INTEGER");
                string lo = Strip(Conv(Expr(ix.lo), Ty.Int)), hi = Strip(Conv(Expr(ix.hi), Ty.Int));
                string st = ix.step == null ? "1" : Strip(Conv(Expr(ix.step), Ty.Int));
                string loT = Temp("int", "__f"), stT = Temp("int", "__f"), nT = Temp("int", "__n"), cT = Temp("int", "__c"), svT = Temp("int", "__f");
                sb.Append(loT).Append(" = ").Append(lo).Append("; ").Append(stT).Append(" = ").Append(st).Append("; ")
                  .Append(nT).Append(" = Math.Max(0, (").Append(hi).Append(" - ").Append(loT).Append(" + ").Append(stT).Append(") / ").Append(stT).Append("); ")
                  .Append(svT).Append(" = ").Append(v.C).Append("; ");
                info.Add((v, loT, stT, nT, cT));
                sv.Add((v, svT));
            }
            string total = string.Join(" * ", info.Select(i => i.n));
            string Nest(string inner)
            {
                var o = new StringBuilder();
                foreach (var i in info) o.Append("for (").Append(i.c).Append(" = 0; ").Append(i.c).Append(" < ").Append(i.n).Append("; ").Append(i.c).Append("++) { ")
                    .Append(i.v.C).Append(" = ").Append(i.lo).Append(" + ").Append(i.c).Append(" * ").Append(i.st).Append("; ");
                o.Append(inner);
                foreach (var i in info) o.Append("} ");
                return o.ToString();
            }
            string Restore() => string.Concat(sv.Select(p => p.v.C + " = " + p.save + "; "));
            string cond = fb.Mask == null ? null : Cond(fb.Mask);
            bool hazard = Mentions(a.Rhs, lr.Name) || (fb.Mask != null && Mentions(fb.Mask, lr.Name));
            if (!hazard)
            {
                string one = Assign(a.Lhs, a.Rhs);
                sb.Append(Nest(cond == null ? one : "if (" + cond + ") { " + one + " } ")).Append(Restore());
                return sb.ToString().TrimEnd();
            }
            // the right side of every iteration is worked out before any of them is stored
            var lt = Lvalue(a.Lhs).T;
            string cnt = Temp("int", "__n");
            string ok = Temp("bool[]", "__m");
            TempElems(lt, total, cnt, out string make, out string elem);
            sb.Append(ok).Append(" = new bool[").Append(total).Append("]; ").Append(make).Append(cnt).Append(" = 0; ");
            string lhsRaw = null;
            string p1 = (cond == null ? ok + "[" + cnt + "] = true; " : ok + "[" + cnt + "] = " + cond + "; ")
                + "if (" + ok + "[" + cnt + "]) { " + Assign(new RawExpr { Code = elem, T = lt, Ref = !lt.IsChar && !lt.IsDeriv }, a.Rhs) + " } " + cnt + "++; ";
            sb.Append(Nest(p1));
            sb.Append(cnt).Append(" = 0; ");
            string p2 = "if (" + ok + "[" + cnt + "]) { " + Assign(a.Lhs, new RawExpr { Code = elem, T = lt }) + " } " + cnt + "++; ";
            sb.Append(Nest(p2)).Append(Restore());
            _ = lhsRaw;
            return sb.ToString().TrimEnd();
        }
    }
}
