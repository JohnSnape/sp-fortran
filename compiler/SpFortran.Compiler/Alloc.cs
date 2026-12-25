using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        // ================================================================ allocatable arrays


        void AllocDecl(Unit x, Sym s, string name, SK k, StringBuilder m)
        {
            string t = Cs(s.T), ty = "FAlloc<" + t + ">";
            switch (k)
            {
                case SK.Dummy: return;
                case SK.Param: throw new CompileError(x.File, x.Line, name + " can't be both ALLOCATABLE and a PARAMETER");
                case SK.Equiv: throw new CompileError(x.File, x.Line, "EQUIVALENCE of the ALLOCATABLE array " + name + " isn't supported");
                case SK.Common:
                    {
                        if (s.ModOrig == null) throw new CompileError(x.File, x.Line, "the ALLOCATABLE array " + name + " can't be in COMMON");
                        string f = "__MODA_" + s.Common + "_" + s.ModOrig;
                        if (!statics.ToString().Contains(" " + f + " = ")) statics.Append("    static readonly ").Append(ty).Append(' ').Append(f).Append(" = new ").Append(ty).Append('(').Append(s.Dims.Count).Append(");\n");
                        m.Append("        ").Append(ty).Append(' ').Append(name).Append(" = ").Append(f).Append(";\n");
                        return;
                    }
                case SK.Static:
                    {
                        string f = StaticField(s);
                        statics.Append("    static readonly ").Append(ty).Append(' ').Append(f).Append(" = new ").Append(ty).Append('(').Append(s.Dims.Count).Append(");\n");
                        m.Append("        ").Append(ty).Append(' ').Append(name).Append(" = ").Append(f).Append(";\n");
                        return;
                    }
                default:
                    if (k == SK.FuncResult) throw new CompileError(x.File, x.Line, "a function result can't be an ALLOCATABLE array");
                    m.Append("        ").Append(ty).Append(' ').Append(name).Append(" = new ").Append(ty).Append('(').Append(s.Dims.Count).Append(");\n");
                    return;
            }
        }

        string AllocStatement(AllocStmt al)
        {
            var sb = new StringBuilder();
            X stat = null;
            if (al.Stat != null)
            {
                stat = Lvalue(al.Stat);
                if (!stat.T.IsInt) throw Err("STAT= needs an INTEGER variable");
                sb.Append(stat.C).Append(" = 0; ");
            }
            foreach (var it in al.Items)
            {
                string name = it.Ref.Name;
                if (!u.Syms.TryGetValue(name, out var s) || !s.Alloc) throw Err(name + " isn't an ALLOCATABLE array");
                s.Used = true;
                string call;
                if (al.Dealloc) call = stat == null ? name + ".Deallocate();" : "__st = " + name + ".TryDeallocate();";
                else
                {
                    if (it.Dims.Count != s.Dims.Count) throw Err(name + " has " + s.Dims.Count + " dimension" + (s.Dims.Count == 1 ? "" : "s") + ", not " + it.Dims.Count);
                    var bs = string.Join(", ", it.Dims.SelectMany(d => new[] { Strip(Conv(Expr(d.Lo), Ty.Int)), Strip(Conv(Expr(d.Hi), Ty.Int)) }));
                    call = stat == null ? name + ".Allocate(" + bs + ");" : "__st = " + name + ".TryAllocate(" + bs + ");";
                }
                if (stat != null) sb.Append("{ int __st; ").Append(call).Append(" if (__st != 0) ").Append(stat.C).Append(" = __st; } ");
                else sb.Append(call).Append(' ');
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>The array argument of ALLOCATED, SIZE, LBOUND and UBOUND.</summary>
        Sym ArraySym(string fn, List<Expr> args)
        {
            if (args.Count == 0 || args[0] is not NameRef r || r.Args != null || r.HasSub || r.Next != null || !u.Syms.TryGetValue(r.Name, out var s) || !s.IsArray)
                throw Err(fn + " needs an array");
            s.Used = true;
            return s;
        }

        string ExtOf(Sym s, int i)
        {
            if (s.Alloc) return s.Name + ".Ext[" + i + "]";
            var d = s.Dims[i];
            if (d.Hi == null) throw Err("the size of assumed-size array " + s.Name + " isn't known");
            if (d.Lo is Const lo && d.Hi is Const hi) return Math.Max(0, hi.I - lo.I + 1).ToString(CultureInfo.InvariantCulture);
            if (i < s.Dims.Count - 1) return ExtCode(s, i);
            return "Math.Max(0, " + Conv(ExprNoMark(d.Hi), Ty.Int) + " - " + LoCode(s, i) + " + 1)";
        }

        int DimArg(Sym s, List<Expr> args, string fn)
        {
            if (args.Count == 1)
            {
                if (s.Dims.Count != 1) throw Err(fn + " of " + s.Name + " needs the dimension as a second argument");
                return 0;
            }
            if (args.Count != 2) throw Err(fn + " takes 1 or 2 arguments");
            var c = Fold.Convert(FoldExpr(args[1]), Ty.Int);
            if (c == null) throw Err("the dimension given to " + fn + " must be a constant");
            if (c.I < 1 || c.I > s.Dims.Count) throw Err(s.Name + " has no dimension " + c.I);
            return (int)c.I - 1;
        }

        X ArrayIntrinsic(string name, List<Expr> args)
        {
            if (name == "SIZE" && args.Count >= 1 && args[0] is NameRef sn && u.Syms.TryGetValue(sn.Name, out var ssym) && IsSectionRef(sn, ssym))
            {
                var si = Analyze(sn, ssym);
                if (args.Count == 1) return new X(si.Count, Ty.Int);
                var dc = Fold.Convert(FoldExpr(args[1]), Ty.Int);
                if (dc == null || dc.I < 1 || dc.I > si.Ranges.Count) throw Err("SIZE of a section needs a constant dimension from 1 to " + si.Ranges.Count);
                return new X(si.Ranges[(int)dc.I - 1].ext, Ty.Int);
            }
            if (name == "SIZE" && args.Count >= 1 && args[0] is not DefaultArg
                && !(args[0] is NameRef an && u.Syms.TryGetValue(an.Name, out var asym) && asym.IsArray) && IsArrayExpr(args[0]))
            {
                // SIZE of an array expression (A + B, PACK(...), MATMUL(...))
                if (args.Count == 2 && args[1] is not DefaultArg && ConstDim("SIZE", args[1], ExtentsOf("SIZE", args[0]).Count) != 1 && ExtentsOf("SIZE", args[0]).Count == 1)
                    throw Err("SIZE of an expression with DIM= isn't supported unless it is a vector");
                if (args[0] is NameRef pk && pk.Name == "PACK" && pk.Args != null && !u.Syms.ContainsKey("PACK"))
                {
                    // the size of PACK's result is known without making it: that of the VECTOR, or the number of true places in the MASK
                    if (pk.Args.Count == 3) return new X(ArrayOperand("PACK", pk.Args[2]).n, Ty.Int);
                    if (pk.Args.Count == 2) { var (pm, pn, _) = ArrayOperand("PACK", pk.Args[1]); return new X("FOps.Count(" + pm + ", " + pn + ")", Ty.Int); }
                }
                var rf = new List<AShape>();
                ArrayRefs(args[0], rf);
                string cnt = Shape(rf, out string chk);
                if (cnt.Contains("__pn")) throw Err("SIZE of an expression that contains PACK isn't supported (put the PACK in an array first)");
                if (args.Count == 2 && args[1] is not DefaultArg)
                {
                    var ex = ExtentsOf("SIZE", args[0]);
                    int dd = ConstDim("SIZE", args[1], ex.Count);
                    if (ex.Count > 1) { preBuf.Append(chk); return new X(ex[dd - 1], Ty.Int); }
                }
                preBuf.Append(chk);
                return new X(cnt, Ty.Int);
            }
            var s = ArraySym(name, args);
            switch (name)
            {
                case "ALLOCATED":
                    if (args.Count != 1) throw Err("ALLOCATED takes 1 argument");
                    if (!s.Alloc) throw Err("ALLOCATED needs an ALLOCATABLE array");
                    return new X(s.Name + ".IsAlloc", Ty.Log);
                case "SIZE":
                    if (args.Count == 1) return new X(CountCode(s), Ty.Int);
                    return new X(ExtOf(s, DimArg(s, args, name)), Ty.Int);
                case "LBOUND":
                    return new X(LoCode(s, DimArg(s, args, name)), Ty.Int);
                default: // UBOUND
                    {
                        int i = DimArg(s, args, name);
                        return new X("(" + LoCode(s, i) + " + " + ExtOf(s, i) + " - 1)", Ty.Int);
                    }
            }
        }
    }
}
