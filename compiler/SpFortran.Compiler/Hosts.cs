using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SpFortran.Compiler
{
    /// <summary>Walks every object of a program unit's tree (statements, expressions, symbols).</summary>
    static class AstWalk
    {
        public static void Walk(object root, Action<object> visit)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            void Go(object o)
            {
                if (o == null || o is string) return;
                var t = o.GetType();
                if (t.IsPrimitive || t.IsEnum) return;
                if (!t.IsValueType && !seen.Add(o)) return;
                if (o is IDictionary d) { foreach (DictionaryEntry e in d) Go(e.Value); return; }
                if (o is IEnumerable en) { foreach (var x in en) Go(x); return; }
                if (t.Namespace != "SpFortran.Compiler" && !(t.IsGenericType && t.FullName.StartsWith("System.ValueTuple"))) return;
                visit(o);
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (f.Name == "Host") continue;
                    Go(f.GetValue(o));
                }
            }
            Go(root);
        }
    }

    public sealed partial class Emitter
    {
        // ================================================================ internal procedures

        /// <summary>An internal procedure (after CONTAINS) sees its host's variables. They are passed to it as extra
        /// arguments: every call, in the host and in the other internal procedures, gets the variables it needs added, and
        /// the procedure declares them as dummy arguments. All the usual machinery then does the rest.</summary>
        void AssociateHosts()
        {
            foreach (var g in units.Where(x => x.Host != null).GroupBy(x => x.Host).ToList())
            {
                var H = g.Key;
                var ins = g.ToList();
                var insByName = ins.ToDictionary(i => i.Name);

                // names used in the host's own statements (a name that has no declaration but is used there is a host variable too)
                var hostUsed = new HashSet<string>();
                AstWalk.Walk(H.Body, o => { if (o is NameRef n && n.Args == null) hostUsed.Add(n.Name); });
                AstWalk.Walk(H.Syms, o => { if (o is NameRef n && n.Args == null) hostUsed.Add(n.Name); });

                bool HostVar(string n)
                {
                    if (byName.ContainsKey(n) || insByName.ContainsKey(n)) return false;
                    if (n == H.Name || n == H.ResultName) return false;
                    if (H.Syms.TryGetValue(n, out var hs))
                    {
                        if (hs.External || hs.Intrinsic || hs.StmtFunc != null) return false;
                        return Declared(hs) || hostUsed.Contains(n);
                    }
                    return hostUsed.Contains(n) && !H.ImplicitNone;
                }

                // "V(K) = ..." as the first statement of an internal procedure looks like a statement function when V is a host
                // array, because the procedure doesn't declare V: turn it back into an assignment
                foreach (var i in ins)
                {
                    int at = 0;
                    foreach (var name in i.SymOrder.ToList())
                    {
                        var sf = i.Syms[name].StmtFunc;
                        if (sf == null || !H.Syms.TryGetValue(name, out var ha) || !ha.IsArray) continue;
                        i.Body.Insert(at++, new AssignStmt
                        {
                            File = sf.File, Line = sf.Line,
                            Lhs = new NameRef { Name = name, Args = sf.Args.Select(a => (Expr)new NameRef { Name = a }).ToList() },
                            Rhs = sf.Body
                        });
                        i.Syms.Remove(name);
                        i.SymOrder.Remove(name);
                    }
                }

                var free = new Dictionary<Unit, HashSet<string>>();
                var calls = new Dictionary<Unit, HashSet<string>>();
                foreach (var i in ins)
                {
                    var names = new HashSet<string>();
                    var called = new HashSet<string>();
                    AstWalk.Walk(i, o =>
                    {
                        if (o is NameRef n) { names.Add(n.Name); called.Add(n.Name); }
                        else if (o is CallStmt c) called.Add(c.Name);
                        var vf = o.GetType().GetField("Var");
                        if (vf != null && vf.FieldType == typeof(string) && vf.GetValue(o) is string vs) names.Add(vs);
                    });
                    var mine = new HashSet<string>();
                    foreach (var n in names)
                        if (!LocallyDeclared(i, n) && HostVar(n)) mine.Add(n);
                    free[i] = mine;
                    calls[i] = called;
                }
                // what a sibling needs, its callers need too; and a variable's bounds can use other host variables
                for (bool changed = true; changed;)
                {
                    changed = false;
                    foreach (var i in ins)
                    {
                        var set = free[i];
                        int before = set.Count;
                        foreach (var c in calls[i])
                            if (insByName.TryGetValue(c, out var j) && j != i && !LocallyDeclaredArray(i, c))
                                foreach (var v in free[j]) set.Add(v);
                        foreach (var v in set.ToList())
                            if (H.Syms.TryGetValue(v, out var hs))
                                AstWalk.Walk(new object[] { hs.Dims, hs.T }, o =>
                                {
                                    if (o is NameRef n && HostVar(n.Name) && !LocallyDeclared(i, n.Name)) set.Add(n.Name);
                                });
                        if (set.Count != before) changed = true;
                    }
                }

                var extra = new Dictionary<string, List<string>>();
                foreach (var i in ins)
                {
                    var order = free[i].OrderBy(n => H.SymOrder.IndexOf(n) < 0 ? int.MaxValue : H.SymOrder.IndexOf(n)).ThenBy(n => n, StringComparer.Ordinal).ToList();
                    foreach (var n in order)
                        if (H.Syms.TryGetValue(n, out var hs) && hs.IsParam) i.HostParams.Add(n); else i.HostVars.Add(n);
                    if (i.HostVars.Count > 0) extra[i.Name] = i.HostVars;
                }
                if (extra.Count == 0) continue;

                // add the extra arguments at every call
                foreach (var y in new[] { H }.Concat(ins))
                    AstWalk.Walk(y, o =>
                    {
                        if (o is CallStmt c && extra.TryGetValue(c.Name, out var cv))
                            foreach (var v in cv) c.Args.Add(new NameRef { Name = v });
                        else if (o is NameRef n && n.Args != null && extra.TryGetValue(n.Name, out var fv) && !LocallyDeclaredArray(y, n.Name))
                            foreach (var v in fv) n.Args.Add(new NameRef { Name = v });
                    });
            }
        }

        static bool Declared(Sym s) => s.Typed || s.IsArray || s.IsDummy || s.Common != null || s.IsParam || s.Equiv >= 0 || s.Save || s.InData;

        static bool LocallyDeclared(Unit i, string n) =>
            n == i.Name || n == i.ResultName || i.Syms.TryGetValue(n, out var s) && (Declared(s) || s.External || s.Intrinsic || s.StmtFunc != null);

        static bool LocallyDeclaredArray(Unit i, string n) => i.Syms.TryGetValue(n, out var s) && s.IsArray;

        /// <summary>Before an internal procedure is resolved: its host variables become dummy arguments (after the real ones),
        /// and the host's constants are copied.</summary>
        void ApplyHost(Unit x)
        {
            var H = x.Host;
            foreach (var n in x.HostParams)
            {
                var hs = H.Syms[n];
                var d = x.Get(n);
                d.IsParam = true; d.ParamVal = hs.ParamVal; d.T = hs.T; d.Typed = true; d.Dims = hs.Dims;
            }
            foreach (var n in x.HostVars)
            {
                var hs = H.Get(n);
                var d = x.Get(n);
                d.T = hs.T; d.Typed = true; d.Dims = hs.Dims; d.Alloc = hs.Alloc; d.DummyIndex = x.Args.Count;
                x.Args.Add(n);
            }
        }
    }
}
