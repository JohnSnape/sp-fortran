using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    /// <summary>One parameter of a procedure as C# sees it.</summary>
    sealed class Param
    {
        public string Cs;      // "ref float", "FArr<float>", "FStr", "FChars", or a delegate type
        public Ty T;
        public bool Arr;
        public string Proc;    // for a procedure parameter: the key of its signature
    }

    /// <summary>The C# signature of a procedure passed as an argument (a dummy procedure).</summary>
    sealed class Sig
    {
        public string Ret;     // "void", "int" (alternate returns) or a C# type
        public Ty RetT;
        public List<Param> P = new();
        public string Key => Ret + "(" + string.Join(",", P.Select(p => p.Cs)) + ")";
    }

    public sealed partial class Emitter
    {
        // ---- dummy procedures ----
        // A dummy argument used as a subroutine or function is a C# delegate. Its signature comes
        // from how the subprogram calls it, or from the procedure the caller passes; the two are
        // unified over a few dry-run passes of the emitter before the real one.
        readonly Dictionary<string, Sig> procSig = new();      // "UNIT.DUMMY" -> signature
        readonly Dictionary<string, string> delegates = new(); // signature key -> delegate name
        bool dry;          // dry-run pass: work out signatures and flags, throw the output away
        bool unknownSig;   // a dry run met a signature it couldn't settle yet

        static string ProcKey(Unit x, string dummy) => (x.Parent ?? x).Name + "." + dummy;

        readonly Dictionary<string, Sig> delegateSig = new();

        string DelegateName(Sig s)
        {
            if (!delegates.TryGetValue(s.Key, out var n))
            {
                n = "__Proc" + (delegates.Count + 1);
                delegates[s.Key] = n;
                delegateSig[s.Key] = s;
            }
            return n;
        }

        string DelegateDecls()
        {
            var sb = new StringBuilder();
            foreach (var kv in delegates.ToList())
            {
                var sig = delegateSig[kv.Key];
                sb.Append("    public delegate ").Append(sig.Ret).Append(' ').Append(kv.Value).Append('(')
                  .Append(string.Join(", ", sig.P.Select((p, i) => p.Cs + " a" + (i + 1)))).Append(");\n");
            }
            return sb.ToString();
        }

        /// <summary>The parameter a dummy argument becomes.</summary>
        Param ParamOf(Unit x, Sym s)
        {
            if (s.IsProcDummy)
            {
                procSig.TryGetValue(ProcKey(x, s.Name), out var sig);
                if (sig == null)
                {
                    if (dry) { unknownSig = true; return new Param { Cs = "object", Proc = "?" }; }
                    throw new CompileError(x.File, x.Line, "can't tell how dummy procedure " + s.Name + " of " + x.Name + " is called: call it, or pass it on to a routine that does");
                }
                return new Param { Cs = DelegateName(sig), Proc = sig.Key };
            }
            if (s.T.IsDeriv) return new Param { Cs = "FRec", T = s.T, Arr = s.IsArray };
            if (s.IsArray) return new Param { Cs = ArrType(s), T = s.T, Arr = true };
            if (s.T.IsChar) return new Param { Cs = "FStr", T = s.T };
            return new Param { Cs = "ref " + Cs(s.T), T = s.T };
        }

        /// <summary>The C# signature of a subroutine or function in this compilation.</summary>
        Sig UnitSig(Unit x)
        {
            var sig = new Sig();
            if (x.Kind == "FUNCTION") { sig.Ret = Cs(x.FuncType); sig.RetT = x.FuncType; }
            else sig.Ret = HasAlt(x) ? "int" : "void";
            if (x.Kind == "FUNCTION" && x.FuncType.IsChar && x.FuncType.Len < 0) sig.P.Add(new Param { Cs = "int", T = Ty.Int });
            foreach (var a in x.Args)
                if (a != "*") sig.P.Add(ParamOf(x, x.Syms[a]));
            return sig;
        }

        Sig MergeSig(string key, Sig s)
        {
            if (s.P.Any(p => p.Proc == "?")) { unknownSig = true; return procSig.TryGetValue(key, out var k) ? k : null; }
            if (procSig.TryGetValue(key, out var old))
            {
                if (old.Key != s.Key) throw Err("procedure argument used two different ways: " + old.Key + " and " + s.Key);
                return old;
            }
            procSig[key] = s;
            return s;
        }

        /// <summary>A call of dummy procedure p (as a subroutine, or as a function when func).</summary>
        X CallProcDummy(Sym p, List<Expr> args, bool func)
        {
            string key = ProcKey(u, p.Name);
            p.Used = true;
            if (!procSig.TryGetValue(key, out var sig))
            {
                // the first call decides the signature
                sig = new Sig { Ret = func ? Cs(p.T) : "void", RetT = func ? p.T : Ty.None };
                foreach (var a in args)
                {
                    if (a is NameRef r && r.AltReturn >= 0) throw Err("alternate returns through a dummy procedure aren't supported");
                    if (a is NameRef w && w.Args == null && !w.HasSub && u.Syms.TryGetValue(w.Name, out var ws) && ws.IsArray)
                        sig.P.Add(new Param { Cs = ArrType(ws), T = ws.T, Arr = true });
                    else if (a is NameRef pr && pr.Args == null && IsProcName(pr.Name, out var psig))
                    {
                        if (psig == null) { unknownSig = true; return new X("default", func ? p.T : Ty.None); }
                        sig.P.Add(new Param { Cs = DelegateName(psig), Proc = psig.Key });
                    }
                    else
                    {
                        var x = Expr(a);
                        sig.P.Add(x.T.IsChar ? new Param { Cs = "FStr", T = x.T } : x.T.IsDeriv ? new Param { Cs = "FRec", T = x.T } : new Param { Cs = "ref " + Cs(x.T), T = x.T });
                    }
                }
                sig = MergeSig(key, sig);
                if (sig == null) return new X("default", func ? p.T : Ty.None);
            }
            if (func && sig.Ret == "void") throw Err(p.Name + " is called as a subroutine elsewhere");
            if (!func && sig.Ret != "void") throw Err(p.Name + " is used as a function elsewhere");
            if (args.Count != sig.P.Count) throw Err(p.Name + " is called with " + sig.P.Count + " arguments elsewhere");
            var parts = new List<string>();
            for (int i = 0; i < args.Count; i++) parts.Add(ActualFor(args[i], sig.P[i], p.Name, i));
            return new X(p.Name + "(" + string.Join(", ", parts) + ")", func ? sig.RetT : Ty.None);
        }

        /// <summary>Whether name, used as an actual argument, is a procedure: a dummy procedure,
        /// or a name declared EXTERNAL or INTRINSIC (Fortran 77 requires that). sig is its
        /// signature when known.</summary>
        bool IsProcName(string name, out Sig sig)
        {
            sig = null;
            if (!u.Syms.TryGetValue(name, out var s)) return false;
            if (s.IsProcDummy)
            {
                procSig.TryGetValue(ProcKey(u, name), out sig);
                return true;
            }
            if (s.External)
            {
                if (byName.TryGetValue(name, out var unit) && unit.Kind != "PROGRAM" && unit.Kind != "BLOCKDATA")
                {
                    sig = UnitSig(unit);
                    if (sig.P.Any(p => p.Proc == "?")) sig = null;
                }
                else throw Err(name + " is EXTERNAL but isn't in the files being compiled");
                return true;
            }
            return s.Intrinsic;
        }

        /// <summary>An actual argument for a parameter of a dummy procedure's signature.</summary>
        string ActualFor(Expr a, Param prm, string callee, int i)
        {
            if (prm.Proc != null)
            {
                if (a is not NameRef r || r.Args != null || !IsProcName(r.Name, out var s))
                    throw Err("argument " + (i + 1) + " of " + callee + " must be a procedure");
                return ProcActual(r.Name, prm, callee, i);
            }
            var ds = new Sym { Name = "?", T = prm.T, Dims = prm.Arr ? new List<Dim> { new Dim() } : null };
            return Actual(a, ds, callee, i);
        }

        /// <summary>A procedure name passed where the callee expects a procedure with signature
        /// prm (or, when prm.Proc is null in a dry run, an unknown one).</summary>
        string ProcActual(string name, Param prm, string callee, int i)
        {
            u.Syms.TryGetValue(name, out var s);
            if (s != null && s.IsProcDummy)
            {
                // passing our own dummy procedure on
                s.Used = true;
                return name;
            }
            funcNames.Add(name);
            if (byName.TryGetValue(name, out var unit))
            {
                var us = UnitSig(unit);
                if (prm.Proc != null && prm.Proc != "?" && us.Key != prm.Proc)
                    throw Err(name + " doesn't fit argument " + (i + 1) + " of " + callee + ": it is " + us.Key + ", expected " + prm.Proc);
                return name;
            }
            // an intrinsic function passed as an argument (INTRINSIC SIN): wrap it
            if (prm.Proc == null || prm.Proc == "?") { unknownSig = true; return "null"; }
            var sig = procSig.Values.FirstOrDefault(x => x.Key == prm.Proc);
            if (sig == null) { unknownSig = true; return "null"; }
            var saved = stmtFuncArgs;
            stmtFuncArgs = new Dictionary<string, X>();
            var args = new List<Expr>();
            var ps = new List<string>();
            for (int k = 0; k < sig.P.Count; k++)
            {
                string pn = "__a" + (k + 1);
                stmtFuncArgs["__A" + (k + 1)] = new X(pn, sig.P[k].T);
                args.Add(new NameRef { Name = "__A" + (k + 1) });
                ps.Add(sig.P[k].Cs + " " + pn);
            }
            X body;
            try { body = Intrinsic(name, args) ?? throw Err(name + " isn't a subroutine, function or intrinsic in the files being compiled"); }
            finally { stmtFuncArgs = saved; }
            return "(" + DelegateName(sig) + ")((" + string.Join(", ", ps) + ") => " + Strip(Conv(body, sig.RetT)) + ")";
        }

        // ---- finding dummy procedures (Resolve) ----

        /// <summary>Dummies used as subroutines or functions become procedure dummies.</summary>
        void FindProcDummies(Unit x)
        {
            foreach (var a in x.Args)
                if (a != "*" && x.Syms[a].External) x.Syms[a].IsProcDummy = true;
            void E(Expr e)
            {
                switch (e)
                {
                    case NameRef r:
                        if (r.Args != null)
                        {
                            if (x.Syms.TryGetValue(r.Name, out var s) && s.IsDummy && !s.IsArray && s.StmtFunc == null && !(s.T.IsChar && r.Args.Count == 0))
                                s.IsProcDummy = true;
                            foreach (var a in r.Args) E(a);
                        }
                        E(r.Lo); E(r.Hi);
                        break;
                    case Unary un: E(un.X); break;
                    case Binary bi: E(bi.A); E(bi.B); break;
                    case ImpliedDo id: foreach (var i in id.Items) E(i); E(id.E1); E(id.E2); E(id.E3); break;
                }
            }
            void S(Stmt st)
            {
                switch (st)
                {
                    case CallStmt c:
                        if (x.Syms.TryGetValue(c.Name, out var s) && s.IsDummy) s.IsProcDummy = true;
                        foreach (var a in c.Args) E(a);
                        break;
                    case AssignStmt a: E(a.Lhs); E(a.Rhs); break;
                    case LogicalIf li: E(li.Cond); S(li.Then); break;
                    case IfBlock ib:
                        foreach (var arm in ib.Arms) { E(arm.cond); foreach (var b in arm.body) S(b); }
                        if (ib.Else != null) foreach (var b in ib.Else) S(b);
                        break;
                    case DoLoop d: E(d.E1); E(d.E2); E(d.E3); foreach (var b in d.Body) S(b); break;
                    case WhereBlock wb:
                        foreach (var arm in wb.Arms) { E(arm.mask); foreach (var b in arm.body) S(b); }
                        if (wb.Else != null) foreach (var b in wb.Else) S(b);
                        break;
                    case ForallBlock fb: foreach (var ix in fb.Idx) { E(ix.lo); E(ix.hi); E(ix.step); } E(fb.Mask); foreach (var b in fb.Body) S(b); break;
                    case DoWhile w: E(w.Cond); foreach (var b in w.Body) S(b); break;
                    case ArithIf ai: E(ai.X); break;
                    case ComputedGoto cg: E(cg.Index); break;
                    case IoStmt io: E(io.Unit); E(io.Fmt); foreach (var i in io.Items) E(i); foreach (var v in io.Spec.Values) E(v); break;
                    case ReturnStmt r: E(r.Alt); break;
                }
            }
            foreach (var st in x.Body) S(st);
            foreach (var s in x.Syms.Values) if (s.StmtFunc != null) E(s.StmtFunc.Body);
        }
    }
}
