using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        // ================================================================ derived types

        Dictionary<string, TypeDef> types = new();

        TypeDef Def(string name)
        {
            if (!types.TryGetValue(name, out var d)) throw Err("the type " + name + " isn't defined");
            PrepareType(d);
            return d;
        }

        int TypeSize(string name) => Def(name).Size;

        /// <summary>Works out the layout of a type: components one after the other, with no padding (like COMMON).</summary>
        void PrepareType(TypeDef d)
        {
            if (d.Ready) return;
            d.Ready = true;
            var (su, sf, sl) = (u, curFile, curLine);
            u = d.Home ?? u; curFile = d.File; curLine = d.Line;
            try
            {
                int off = 0;
                foreach (var c in d.Comps)
                {
                    if (c.T.IsChar && c.T.LenExpr != null)
                    {
                        var cv = Fold.Convert(FoldExpr(c.T.LenExpr), Ty.Int);
                        if (cv == null) throw Err("the length of component " + c.Name + " must be a constant");
                        c.T = Ty.Chr((int)cv.I);
                    }
                    if (c.T.IsChar && c.T.Len <= 0) throw Err("component " + c.Name + " needs a CHARACTER length");
                    if (c.T.IsDeriv && c.T.TypeName == d.Name) throw Err("the type " + d.Name + " can't contain itself (pointers aren't supported)");
                    if (c.Dims != null)
                        foreach (var dim in c.Dims)
                        {
                            var lo = FoldExpr(dim.Lo); if (lo != null) dim.Lo = Fold.Convert(lo, Ty.Int);
                            if (dim.Hi == null || dim.Lo is not Const) throw Err("component " + c.Name + " needs constant bounds (allocatable components aren't supported)");
                            var hi = FoldExpr(dim.Hi); if (hi != null) dim.Hi = Fold.Convert(hi, Ty.Int);
                            if (dim.Hi is not Const) throw Err("component " + c.Name + " needs constant bounds (allocatable components aren't supported)");
                        }
                    d.Offset[c.Name] = off;
                    int n = c.Dims == null ? 1 : Count(c);
                    off += Fold.Size(c.T) * n;
                }
                d.Size = off;
                foreach (var ds in d.Defaults)
                {
                    string name = ((NameRef)ds.Targets[0]).Name;
                    var cv = FoldExpr(ds.Values[0].value);
                    if (cv == null) throw Err("the default value of component " + name + " must be a constant");
                    d.Init[name] = cv;
                }
            }
            finally { u = su; curFile = sf; curLine = sl; }
        }

        /// <summary>Statements that give a new value of the type its default component values (null when it has none).</summary>
        string DefaultInit(string rec, TypeDef d, string ind)
        {
            var sb = new StringBuilder();
            foreach (var c in d.Comps)
            {
                int off = d.Offset[c.Name];
                int n = c.Dims == null ? 1 : Count(c);
                int sz = Fold.Size(c.T);
                if (c.T.IsDeriv)
                {
                    var inner = Def(c.T.TypeName);
                    for (int k = 0; k < n; k++)
                    {
                        string sub = DefaultInit(rec + ".Sub(" + (off + k * sz) + ")", inner, ind);
                        if (sub != null) sb.Append(sub);
                    }
                    continue;
                }
                if (!d.Init.TryGetValue(c.Name, out var cv)) continue;
                for (int k = 0; k < n; k++)
                {
                    int o = off + k * sz;
                    if (c.T.IsChar) sb.Append(ind).Append(rec).Append(".Str(").Append(o).Append(", ").Append(c.T.Len).Append(").Assign(").Append(ConstCode(cv)).Append(");\n");
                    else sb.Append(ind).Append(rec).Append(".Put<").Append(Cs(c.T)).Append(">(").Append(o).Append(", ").Append(ConstCode(Fold.Convert(cv, c.T))).Append(");\n");
                }
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        /// <summary>The declaration of a variable of derived type.</summary>
        void DerivDecl(Unit x, Sym s, string name, SK k, StringBuilder m)
        {
            var d = Def(s.T.TypeName);
            int n = s.IsArray ? Count(s) : 1;
            switch (k)
            {
                case SK.Dummy: return;
                case SK.Common:
                    m.Append("        FRec ").Append(name).Append(" = new FRec(").Append(CommonField(s.Common)).Append(", ").Append(s.Offset).Append(");\n");
                    return;
                case SK.Equiv: throw new CompileError(x.File, x.Line, "EQUIVALENCE of the derived-type variable " + name + " isn't supported");
                case SK.Param: throw new CompileError(x.File, x.Line, "a PARAMETER of derived type isn't supported");
            }
            if (n < 0) throw new CompileError(s.DeclFile ?? x.File, s.DeclLine > 0 ? s.DeclLine : x.Line, "array " + name + " needs constant bounds (only dummy arguments can have variable bounds)");
            string loop(string rec, string ind)
            {
                if (!s.IsArray) return DefaultInit(rec, d, ind);
                string one = DefaultInit("__r", d, ind + "    ");
                if (one == null) return null;
                return ind + "for (int __k = 0; __k < " + n + "; __k++) { var __r = " + rec + ".Sub(__k * " + d.Size + ");\n" + one + ind + "}\n";
            }
            if (k == SK.Static)
            {
                string f = StaticField(s);
                statics.Append("    static readonly FRec ").Append(f).Append(" = FRec.New(").Append(d.Size * n).Append(");\n");
                string di = loop(f, "        ");
                if (di != null) init.Append(di);
                m.Append("        FRec ").Append(name).Append(" = ").Append(f).Append(";\n");
                return;
            }
            m.Append("        FRec ").Append(name).Append(" = FRec.New(").Append(d.Size * n).Append(");\n");
            string dl = loop(name, "        ");
            if (dl != null) m.Append(dl);
        }

        // ---- expressions ----

        /// <summary>A derived-type variable, or an element of an array of them: the FRec for it.</summary>
        X DerivBase(NameRef r, Sym s)
        {
            s.Used = true;
            if (IsSectionRef(r, s)) return SectionElem(r, s);
            if (s.IsArray)
            {
                if (r.Args == null) return elemIdx != null ? new X(r.Name + ".Sub(" + elemIdx + " * " + TypeSize(s.T.TypeName) + ")", s.T) : new X(r.Name, s.T);
                return new X(r.Name + ".Sub((" + Index(s, r.Args) + ") * " + TypeSize(s.T.TypeName) + ")", s.T);
            }
            if (r.Args != null) throw Err(r.Name + " isn't an array");
            return new X(r.Name, s.T);
        }

        /// <summary>P%X, P(I)%X, P%V(J)%Y ...</summary>
        X CompChain(NameRef r, Sym s)
        {
            X x;
            if (s == null || !s.T.IsDeriv)
            {
                // a function that returns a derived type: F(A)%X
                if (r.Args == null || !byName.TryGetValue(r.Name, out var fu) || fu.Kind != "FUNCTION")
                    throw Err(r.Name + " isn't a derived-type variable, so it has no components");
                x = FunctionCall(new NameRef { Name = r.Name, Args = r.Args }, s);
                if (!x.T.IsDeriv) throw Err(r.Name + " doesn't return a derived type, so it has no components");
            }
            else x = DerivBase(r, s);
            if (s != null && s.T.IsDeriv && s.IsArray && r.Args == null) throw Err(r.Name + " is an array: say which element (" + r.Name + "(I)%" + r.Next.Name + ")");
            for (var n = r.Next; n != null; n = n.Next)
            {
                if (!x.T.IsDeriv) throw Err("a component of " + x.T + " can't have components");
                var def = Def(x.T.TypeName);
                var c = def.Comps.Find(k => k.Name == n.Name) ?? throw Err("TYPE(" + def.Name + ") has no component " + n.Name);
                int off = def.Offset[c.Name];
                int sz = c.T.IsDeriv ? TypeSize(c.T.TypeName) : Fold.Size(c.T);
                string at = off.ToString(CultureInfo.InvariantCulture);
                bool whole = false;
                if (c.IsArray)
                {
                    if (n.Args == null) whole = true;
                    else at = off + " + (" + Index(c, n.Args) + ") * " + sz;
                }
                else if (n.Args != null && !(c.T.IsChar && n.HasSub && n.Args.Count == 0)) throw Err(n.Name + " isn't an array");
                if (whole)
                {
                    if (n.Next != null) throw Err("select an element of " + n.Name + " before the next %");
                    if (c.T.IsDeriv) return new X(x.C + ".Sub(" + off + ")", c.T);   // the array, from its first element
                    string v = c.T.IsChar ? x.C + ".Chars(" + off + ", " + c.T.Len + ")" : x.C + ".Arr<" + Cs(c.T) + ">(" + off + ", " + sz + ")";
                    return new X(v, c.T) { ArrView = true, ArrRec = x.C, ArrOff = off, ArrSz = sz, ArrN = Count(c) };
                }
                if (c.T.IsDeriv) x = new X(x.C + ".Sub(" + at + ")", c.T);
                else if (c.T.IsChar)
                {
                    x = new X(x.C + ".Str(" + at + ", " + c.T.Len + ")", c.T);
                    if (n.HasSub) x = Substring(x, n);
                }
                else x = new X(x.C + ".At<" + Cs(c.T) + ">(" + at + ")", c.T, true);
            }
            return x;
        }

        /// <summary>A structure constructor: POINT(1.0, 2.0).</summary>
        X Constructor(NameRef r)
        {
            var d = Def(r.Name);
            if (r.Args.Count > d.Comps.Count) throw Err(r.Name + " has " + d.Comps.Count + " components, not " + r.Args.Count);
            var sb = new StringBuilder("FRec.New(" + d.Size + ")");
            for (int i = 0; i < r.Args.Count; i++)
            {
                var c = d.Comps[i];
                if (c.IsArray) throw Err("a structure constructor can't give the array component " + c.Name + " (assign it afterwards)");
                int off = d.Offset[c.Name];
                var v = Expr(r.Args[i]);
                if (c.T.IsDeriv)
                {
                    if (!v.T.IsDeriv || v.T.TypeName != c.T.TypeName) throw Err("component " + c.Name + " should be TYPE(" + c.T.TypeName + ")");
                    sb.Append(".PutRec(").Append(off).Append(", ").Append(TypeSize(c.T.TypeName)).Append(", ").Append(Strip(v.C)).Append(')');
                }
                else if (c.T.IsChar)
                {
                    if (!v.T.IsChar) throw Err("component " + c.Name + " should be CHARACTER");
                    sb.Append(".PutStr(").Append(off).Append(", ").Append(c.T.Len).Append(", ").Append(Strip(v.C)).Append(')');
                }
                else
                {
                    if (v.T.IsChar || v.T.IsDeriv || v.T.IsLog != c.T.IsLog) throw Err("component " + c.Name + " should be " + c.T + ", not " + v.T);
                    sb.Append(".Put<").Append(Cs(c.T)).Append(">(").Append(off).Append(", ").Append(Strip(Conv(v, c.T))).Append(')');
                }
            }
            return new X(sb.ToString(), Ty.Derived(r.Name));
        }

        /// <summary>I/O of a whole array component: its elements in order.</summary>
        void IoCompArray(X w, bool read, StringBuilder sb)
        {
            for (int k = 0; k < w.ArrN; k++)
            {
                int o = w.ArrOff + k * w.ArrSz;
                if (w.T.IsChar) sb.Append(read ? "__F.R(" : "__F.W(").Append(w.ArrRec).Append(".Str(").Append(o).Append(", ").Append(w.T.Len).Append(")); ");
                else if (read) sb.Append("__F.R(ref ").Append(w.ArrRec).Append(".At<").Append(Cs(w.T)).Append(">(").Append(o).Append(")); ");
                else sb.Append("__F.W(").Append(w.ArrRec).Append(".At<").Append(Cs(w.T)).Append(">(").Append(o).Append(")); ");
            }
        }

        string CopyRec(X l, X r)
        {
            if (!r.T.IsDeriv || r.T.TypeName != l.T.TypeName) throw Err("can't assign " + r.T + " to " + l.T);
            return l.C + ".CopyFrom(" + Strip(r.C) + ", " + TypeSize(l.T.TypeName) + ");";
        }

        bool IsWholeDerivArray(Expr e) => e is NameRef r && r.Next == null && r.Args == null && u.Syms.TryGetValue(r.Name, out var s) && s.IsArray && s.T.IsDeriv;

        /// <summary>List-directed I/O of a whole derived-type value: its components in order.</summary>
        void IoDeriv(string rec, Ty t, bool read, StringBuilder sb)
        {
            var d = Def(t.TypeName);
            foreach (var c in d.Comps)
            {
                int off = d.Offset[c.Name];
                int n = c.Dims == null ? 1 : Count(c);
                int sz = c.T.IsDeriv ? TypeSize(c.T.TypeName) : Fold.Size(c.T);
                for (int k = 0; k < n; k++)
                {
                    int o = off + k * sz;
                    if (c.T.IsDeriv) IoDeriv(rec + ".Sub(" + o + ")", c.T, read, sb);
                    else if (c.T.IsChar) sb.Append(read ? "__F.R(" : "__F.W(").Append(rec).Append(".Str(").Append(o).Append(", ").Append(c.T.Len).Append(")); ");
                    else if (read) sb.Append("__F.R(ref ").Append(rec).Append(".At<").Append(Cs(c.T)).Append(">(").Append(o).Append(")); ");
                    else sb.Append("__F.W(").Append(rec).Append(".At<").Append(Cs(c.T)).Append(">(").Append(o).Append(")); ");
                }
            }
        }
    }
}
