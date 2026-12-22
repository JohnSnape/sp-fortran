using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpFortran.Compiler
{
    public sealed partial class Emitter
    {
        // ================================================================ READ / WRITE / PRINT

        static int Flags(Dictionary<string, Expr> spec) =>
            (spec.ContainsKey("ERR") ? 1 : 0) | (spec.ContainsKey("END") ? 2 : 0) | (spec.ContainsKey("IOSTAT") ? 4 : 0);

        int SpecLabel(Dictionary<string, Expr> spec, string key)
        {
            if (!spec.TryGetValue(key, out var e)) return -1;
            if (e is Const c && c.T.IsInt) return (int)c.I;
            throw Err(key + "= needs a statement label");
        }

        /// <summary>After the call that returns the IOSTAT value: store it and take END= / ERR=.</summary>
        string StatusTail(string call, Dictionary<string, Expr> spec)
        {
            int flags = Flags(spec);
            if (flags == 0) return call + ";";
            string t = Temp("int", "__ios");
            var sb = new StringBuilder(t + " = " + call + ";");
            if (spec.TryGetValue("IOSTAT", out var ios))
            {
                var v = Lvalue(ios);
                if (!v.T.IsInt) throw Err("IOSTAT= needs an INTEGER variable");
                sb.Append(' ').Append(v.C).Append(" = ").Append(Conv(new X(t, Ty.Int), v.T)).Append(';');
            }
            // as f2c does it: with only END= or only ERR= (and no IOSTAT=) any nonzero status
            // takes that branch; otherwise negative goes to END=, positive to ERR=
            int end = SpecLabel(spec, "END"), err = SpecLabel(spec, "ERR");
            bool iostat = spec.ContainsKey("IOSTAT");
            if (end > 0 && err < 0 && !iostat) sb.Append(" if (").Append(t).Append(" != 0) goto ").Append(L(end)).Append(';');
            else if (err > 0 && end < 0 && !iostat) sb.Append(" if (").Append(t).Append(" != 0) goto ").Append(L(err)).Append(';');
            else
            {
                if (end > 0) sb.Append(" if (").Append(t).Append(" < 0) goto ").Append(L(end)).Append(';');
                if (err > 0) sb.Append(" if (").Append(t).Append(" > 0) goto ").Append(L(err)).Append(';');
            }
            return sb.ToString();
        }

        string Io(IoStmt io)
        {
            foreach (var k in io.Spec.Keys)
                if (k != "ERR" && k != "END" && k != "IOSTAT" && k != "REC")
                    throw Err(k + "= isn't supported in READ/WRITE");
            if (!io.Read && io.Spec.ContainsKey("END")) throw Err("END= is only for READ");
            if (io.Fmt is NameRef nmn && nmn.Args == null && u.Namelists.TryGetValue(nmn.Name, out var nmVars))
                return NamelistIo(io, nmn.Name, nmVars);
            int flags = Flags(io.Spec);
            bool list = io.Fmt is Star;
            bool unf = io.Fmt == null;
            string rec = null;
            if (io.Spec.TryGetValue("REC", out var recE))
            {
                if (list) throw Err("list-directed I/O can't use REC=");
                rec = Strip(Conv(Expr(recE), Ty.Int));
            }
            string fmt = unf || list ? null : FormatCode(io);

            var sb = new StringBuilder();
            string fl = flags == 0 ? "" : ", " + flags;
            string R = io.Read ? "R" : "W";
            if (io.Unit == null)
            {
                if (unf || rec != null) throw Err("unit * can't be used for unformatted or direct-access I/O");
                sb.Append(list ? (io.Read ? "__F.Rsle(5" : "__F.Wsle(6") : (io.Read ? "__F.Rsfe(5, " : "__F.Wsfe(6, ") + fmt);
                sb.Append(fl).Append("); ");
            }
            else
            {
                var ux = Expr(io.Unit);
                if (ux.T.IsChar)
                {
                    if (unf || rec != null) throw Err("an internal file can only have formatted or list-directed I/O");
                    string target = io.Unit is NameRef r && u.Syms.TryGetValue(r.Name, out var s) && s.IsArray && r.Args == null
                        ? MarkUsed(s, r.Name) + ", " + CountCode(s)
                        : Strip(ux.C);
                    if (list) sb.Append("__F.").Append(R).Append("sli(").Append(target).Append(fl).Append("); ");
                    else sb.Append("__F.").Append(R).Append("sfi(").Append(target).Append(", ").Append(fmt).Append(fl).Append("); ");
                }
                else
                {
                    if (!ux.T.IsInt) throw Err("the unit must be an INTEGER or a CHARACTER variable");
                    string uc = Strip(Conv(ux, Ty.Int));
                    if (unf && rec != null) sb.Append("__F.").Append(R).Append("due(").Append(uc).Append(", ").Append(rec).Append(fl).Append("); ");
                    else if (unf) sb.Append("__F.").Append(R).Append("sue(").Append(uc).Append(fl).Append("); ");
                    else if (rec != null) sb.Append("__F.").Append(R).Append("dfe(").Append(uc).Append(", ").Append(rec).Append(", ").Append(fmt).Append(fl).Append("); ");
                    else if (list) sb.Append("__F.").Append(R).Append("sle(").Append(uc).Append(fl).Append("); ");
                    else sb.Append("__F.").Append(R).Append("sfe(").Append(uc).Append(", ").Append(fmt).Append(fl).Append("); ");
                }
            }
            foreach (var item in io.Items) IoItem(item, io.Read, sb);
            sb.Append(StatusTail("__F.End()", io.Spec));
            return sb.ToString();
        }

        /// <summary>READ / WRITE with a NAMELIST group (libf2c's s_rsne / s_wsne).</summary>
        string NamelistIo(IoStmt io, string group, List<string> vars)
        {
            if (io.Items.Count > 0) throw Err("a NAMELIST READ/WRITE can't have a list of items");
            if (io.Spec.ContainsKey("REC")) throw Err("NAMELIST I/O can't use REC=");
            if (io.Read && io.Spec.ContainsKey("END") == false && false) { }
            int flags = Flags(io.Spec);
            string uc;
            if (io.Unit == null) uc = io.Read ? "5" : "6";
            else
            {
                var ux = Expr(io.Unit);
                if (ux.T.IsChar) throw Err("NAMELIST I/O on an internal file isn't supported yet");
                if (!ux.T.IsInt) throw Err("the unit must be an INTEGER");
                uc = Strip(Conv(ux, Ty.Int));
            }
            string fl = flags == 0 ? "" : ", " + flags;
            var sb = new StringBuilder();
            string q = Fold.CsString(group);
            var syms = new List<Sym>();
            foreach (var n in vars)
            {
                var s = u.Get(n);
                if (s.IsParam) throw Err(n + " is a PARAMETER and can't be in a NAMELIST");
                s.Used = true;
                syms.Add(s);
            }
            if (!io.Read)
            {
                sb.Append("__F.Wsnl(").Append(uc).Append(", ").Append(q).Append(fl).Append("); ");
                for (int i = 0; i < vars.Count; i++)
                {
                    sb.Append("__F.NmlVar(").Append(Fold.CsString(vars[i])).Append("); ");
                    IoItem(new NameRef { Name = vars[i] }, false, sb);
                    if (i < vars.Count - 1) sb.Append("__F.NmlSep(); ");
                }
                sb.Append("__F.NmlEnd(); ");
            }
            else
            {
                sb.Append("__F.Rsnl(").Append(uc).Append(", ").Append(q).Append(fl).Append("); ");
                string v = Temp("int", "__v"), k = Temp("int", "__k");
                var names = string.Join(", ", vars.Select(Fold.CsString));
                var counts = string.Join(", ", syms.Select(s => s.IsArray ? CountCode(s) : "1"));
                var dims = string.Join(", ", syms.Select(s => s.IsArray
                    ? "new[] { " + string.Join(", ", Enumerable.Range(0, s.Dims.Count).SelectMany(i => new[] { LoCode(s, i), ExtCode(s, i) })) + " }"
                    : "null"));
                sb.Append("while ((").Append(v).Append(" = __F.NmlName(new[] { ").Append(names).Append(" }, new[] { ").Append(counts)
                  .Append(" }, new int[][] { ").Append(dims).Append(" })) >= 0) switch (").Append(v).Append(") { ");
                for (int i = 0; i < vars.Count; i++)
                {
                    var s = syms[i];
                    sb.Append("case ").Append(i).Append(": ");
                    if (s.IsArray)
                    {
                        sb.Append("for (").Append(k).Append(" = __F.NmlK0; ").Append(k).Append(" < ").Append(CountCode(s)).Append("; ").Append(k).Append("++) { if (")
                          .Append(k).Append(" > __F.NmlK0 && !__F.NmlMore()) break; ");
                        sb.Append(s.T.IsChar ? "__F.R(" + vars[i] + "[" + k + "]); " : "__F.R(ref " + vars[i] + "[" + k + "]); ").Append("} ");
                    }
                    else IoItem(new NameRef { Name = vars[i] }, true, sb);
                    sb.Append("break; ");
                }
                sb.Append("} ");
            }
            sb.Append(StatusTail("__F.End()", io.Spec));
            return sb.ToString();
        }

        static string MarkUsed(Sym s, string name) { s.Used = true; return name; }

        /// <summary>The format of a READ/WRITE/PRINT as C# code (a string, or an FStr).</summary>
        string FormatCode(IoStmt io)
        {
            if (io.FmtLabel > 0)
            {
                if (!u.Formats.TryGetValue(io.FmtLabel, out var text)) throw Err("no FORMAT statement with label " + io.FmtLabel);
                return Fold.CsString(text);
            }
            if (io.Fmt is Const c && c.T.IsChar) return Fold.CsString(c.S);
            if (io.Fmt is NameRef nr && nr.Args == null && u.Syms.TryGetValue(nr.Name, out var fs) && fs.IsArray)
            {
                fs.Used = true;
                if (fs.T.IsChar) return nr.Name + ".All(" + CountCode(fs) + ")";
                throw Err("a format held in a non-CHARACTER array isn't supported yet");
            }
            var f = Expr(io.Fmt);
            if (f.T.IsChar) return Strip(f.C);
            if (f.T.IsInt && io.Fmt is NameRef)
            {
                // ASSIGN 100 TO IFMT ... WRITE (6, IFMT): pick the FORMAT by the label it holds
                var labels = u.AssignedLabels.Where(l => u.Formats.ContainsKey(l)).OrderBy(l => l).ToList();
                if (labels.Count == 0) throw Err("no FORMAT label is ASSIGNed to " + ((NameRef)io.Fmt).Name);
                var sw = new StringBuilder("(" + f.C + " switch { ");
                foreach (var l in labels) sw.Append(l).Append(" => ").Append(Fold.CsString(u.Formats[l])).Append(", ");
                sw.Append("_ => throw new FortranError(\"no FORMAT with label \" + ").Append(f.C).Append(") })");
                return sw.ToString();
            }
            throw Err("bad format");
        }

        void IoItem(Expr item, bool read, StringBuilder sb)
        {
            if (item is ImpliedDo id)
            {
                var v = VarRef(id.Var, true);
                if (!v.T.IsInt && !v.T.IsReal) throw Err("implied DO variable must be INTEGER or REAL");
                string type = Cs(v.T);
                string e1 = Conv(Expr(id.E1), v.T), e2 = Conv(Expr(id.E2), v.T);
                var step = id.E3 == null ? new Const { T = Ty.Int, I = 1 } : FoldExpr(id.E3);
                if (v.T.IsInt && step != null && step.T.IsInt && (step.I == 1 || step.I == -1))
                {
                    string lim = Temp(type);
                    sb.Append("for (").Append(lim).Append(" = ").Append(Strip(e2)).Append(", ").Append(v.C).Append(" = ").Append(Strip(e1)).Append("; ")
                      .Append(v.C).Append(step.I == 1 ? " <= " : " >= ").Append(lim).Append("; ").Append(v.C).Append(step.I == 1 ? "++" : "--").Append(") { ");
                }
                else
                {
                    string e3 = id.E3 == null ? "1" : Conv(Expr(id.E3), v.T);
                    string a = Temp(type), lim = Temp(type), st = Temp(type), n = Temp("int", "__n");
                    string trip = v.T.IsInt ? "(" + lim + " - " + a + " + " + st + ") / " + st : "(int)((" + lim + " - " + a + " + " + st + ") / " + st + ")";
                    sb.Append("for (").Append(a).Append(" = ").Append(Strip(e1)).Append(", ").Append(lim).Append(" = ").Append(Strip(e2)).Append(", ").Append(st).Append(" = ").Append(Strip(e3))
                      .Append(", ").Append(v.C).Append(" = ").Append(a).Append(", ").Append(n).Append(" = ").Append(trip).Append("; ").Append(n).Append(" > 0; ").Append(n).Append("--, ").Append(v.C).Append(" += ").Append(st).Append(") { ");
                }
                foreach (var i in id.Items) IoItem(i, read, sb);
                sb.Append("} ");
                return;
            }
            // whole array
            if (item is NameRef dr && dr.Args == null && dr.Next == null && !dr.HasSub && u.Syms.TryGetValue(dr.Name, out var dsym) && dsym.T.IsDeriv)
            {
                dsym.Used = true;
                if (dsym.IsArray)
                {
                    string dk = Temp("int", "__k");
                    var sbk = new StringBuilder();
                    IoDeriv(dr.Name + ".Sub(" + dk + " * " + TypeSize(dsym.T.TypeName) + ")", dsym.T, read, sbk);
                    sb.Append("for (").Append(dk).Append(" = 0; ").Append(dk).Append(" < ").Append(CountCode(dsym)).Append("; ").Append(dk).Append("++) { ").Append(sbk).Append("} ");
                }
                else IoDeriv(dr.Name, dsym.T, read, sb);
                return;
            }
            if (item is NameRef r && r.Args == null && r.Next == null && !r.HasSub && u.Syms.TryGetValue(r.Name, out var s) && s.IsArray)
            {
                s.Used = true;
                string k = Temp("int", "__k");
                sb.Append("for (").Append(k).Append(" = 0; ").Append(k).Append(" < ").Append(CountCode(s)).Append("; ").Append(k).Append("++) ");
                if (read) sb.Append(s.T.IsChar ? "__F.R(" + r.Name + "[" + k + "]); " : "__F.R(ref " + r.Name + "[" + k + "]); ");
                else sb.Append("__F.W(").Append(r.Name).Append('[').Append(k).Append("]); ");
                return;
            }
            if (elemIdx == null && IsArrayExpr(item))
            {
                var arefs = new List<AShape>();
                ArrayRefs(item, arefs);
                string an = Shape(arefs, out string achk);
                string ak = Temp("int", "__k");
                sb.Append(achk).Append("for (").Append(ak).Append(" = 0; ").Append(ak).Append(" < ").Append(an).Append("; ").Append(ak).Append("++) { ");
                elemIdx = ak;
                try { IoItem(item, read, sb); }
                finally { elemIdx = null; }
                sb.Append("} ");
                return;
            }
            if (read)
            {
                var x = Lvalue(item);
                if (x.ArrView) { IoCompArray(x, true, sb); return; }
                if (x.T.IsDeriv) { IoDeriv(x.C, x.T, true, sb); return; }
                sb.Append(x.T.IsChar ? "__F.R(" + Strip(x.C) + "); " : "__F.R(ref " + x.C + "); ");
                return;
            }
            var w = Expr(item);
            if (w.ArrView) { IoCompArray(w, false, sb); return; }
            if (w.T.IsDeriv) { IoDeriv(w.C, w.T, false, sb); return; }
            if (w.T.B == BT.Int1 || w.T.B == BT.Int2) sb.Append("__F.W((" + Cs(w.T) + ")" + Paren(w.C) + "); ");
            else sb.Append("__F.W(").Append(Strip(w.C)).Append("); ");
        }

        // ================================================================ OPEN, CLOSE, ...

        string FileOp(FileStmt f)
        {
            string Str(string key)
            {
                if (f.Spec.TryGetValue(key, out var e))
                {
                    var x = Expr(e);
                    if (!x.T.IsChar) throw Err(key + "= needs a CHARACTER value");
                    return "__F.S(" + Strip(x.C) + ")";
                }
                return "null";
            }
            if (f.Kind == "INQUIRE") return Inquire(f);
            string unit = Strip(Conv(Expr(f.Spec["UNIT"]), Ty.Int));
            int flags = Flags(f.Spec);
            switch (f.Kind)
            {
                case "OPEN":
                    {
                        foreach (var k in f.Spec.Keys)
                            if (!new[] { "UNIT", "FILE", "NAME", "STATUS", "ACCESS", "FORM", "RECL", "BLANK", "IOSTAT", "ERR", "CARRIAGECONTROL", "READONLY" }.Contains(k))
                                throw Err("OPEN " + k + "= isn't supported yet");
                        string file = f.Spec.ContainsKey("FILE") ? Str("FILE") : Str("NAME");
                        string recl = f.Spec.TryGetValue("RECL", out var re) ? Strip(Conv(Expr(re), Ty.Int)) : "0";
                        string call = "__F.Open(" + unit + ", " + file + ", " + Str("STATUS") + ", " + Str("ACCESS") + ", " + Str("FORM") + ", " + recl + ", " + Str("BLANK") + ", " + flags + ")";
                        return StatusTail(call, f.Spec);
                    }
                case "CLOSE":
                    return StatusTail("__F.Close(" + unit + ", " + Str("STATUS") + ", " + flags + ")", f.Spec);
                case "REWIND": return StatusTail("__F.Rewind(" + unit + ", " + flags + ")", f.Spec);
                case "BACKSPACE": return StatusTail("__F.Backspace(" + unit + ", " + flags + ")", f.Spec);
                case "ENDFILE": return StatusTail("__F.Endfile(" + unit + ", " + flags + ")", f.Spec);
                default: throw Err(f.Kind + " isn't supported yet");
            }
        }

        string Inquire(FileStmt f)
        {
            bool byFile = f.Spec.ContainsKey("FILE");
            if (byFile == f.Spec.ContainsKey("UNIT")) throw Err("INQUIRE needs either UNIT= or FILE=");
            string unit = byFile ? "-1" : Strip(Conv(Expr(f.Spec["UNIT"]), Ty.Int));
            string file = "null";
            if (byFile)
            {
                var x = Expr(f.Spec["FILE"]);
                if (!x.T.IsChar) throw Err("FILE= needs a CHARACTER value");
                file = "__F.S(" + Strip(x.C) + ")";
            }
            string q = Temp("Inq", "__inq");
            var sb = new StringBuilder(q + " = __F.Inquire(" + unit + ", " + file + ", " + Flags(f.Spec) + "); ");
            foreach (var kv in f.Spec)
            {
                switch (kv.Key)
                {
                    case "UNIT": case "FILE": case "IOSTAT": case "ERR": break;
                    case "EXIST": case "OPENED": case "NAMED":
                        {
                            var v = Lvalue(kv.Value);
                            if (!v.T.IsLog) throw Err(kv.Key + "= needs a LOGICAL variable");
                            string fld = kv.Key == "EXIST" ? "Exist" : kv.Key == "OPENED" ? "Opened" : "Named";
                            sb.Append(v.C).Append(" = ").Append(q).Append('.').Append(fld).Append("; ");
                            break;
                        }
                    case "NUMBER":
                        {
                            var v = Lvalue(kv.Value);
                            if (!v.T.IsInt) throw Err("NUMBER= needs an INTEGER variable");
                            sb.Append(v.C).Append(" = ").Append(Conv(new X(q + ".Number", Ty.Int), v.T)).Append("; ");
                            break;
                        }
                    case "RECL": case "NEXTREC":
                        {
                            var v = Lvalue(kv.Value);
                            if (v.T.B != BT.Int4) throw Err(kv.Key + "= needs an INTEGER variable");
                            sb.Append("__F.Set(ref ").Append(v.C).Append(", ").Append(q).Append(kv.Key == "RECL" ? ".Recl" : ".Nextrec").Append("); ");
                            break;
                        }
                    case "NAME": case "ACCESS": case "SEQUENTIAL": case "DIRECT": case "FORM": case "FORMATTED": case "UNFORMATTED": case "BLANK":
                        {
                            var v = Lvalue(kv.Value);
                            if (!v.T.IsChar) throw Err(kv.Key + "= needs a CHARACTER variable");
                            string fld = kv.Key[0] + kv.Key.Substring(1).ToLowerInvariant();
                            sb.Append("__F.Set(").Append(Strip(v.C)).Append(", ").Append(q).Append('.').Append(fld).Append("); ");
                            break;
                        }
                    default: throw Err("INQUIRE " + kv.Key + "= isn't supported");
                }
            }
            if (Flags(f.Spec) != 0) sb.Append(StatusTail(q + ".Iostat", f.Spec));
            return sb.ToString();
        }

        // ================================================================ DATA

        Dictionary<string, long> dataEnv;

        void EmitData(Unit x)
        {
            foreach (var d in x.Data)
            {
                curFile = d.File; curLine = d.Line;
                var targets = new List<(string baseCode, int index, Ty t, string code)>();
                dataEnv = new Dictionary<string, long>();
                foreach (var t in d.Targets) DataTargets(t, targets);
                dataEnv = null;
                var values = new List<Const>();
                foreach (var (rep, v) in d.Values)
                {
                    int n = 1;
                    if (rep != null)
                    {
                        var rc = Fold.Convert(FoldExpr(rep), Ty.Int);
                        if (rc == null || rc.I < 0) throw Err("bad repeat count in DATA");
                        n = (int)rc.I;
                    }
                    var c = FoldExpr(v);
                    if (c == null) throw Err("DATA values must be constants");
                    for (int i = 0; i < n; i++) values.Add(c);
                }
                if (values.Count != targets.Count)
                    throw Err("DATA has " + targets.Count + " variable" + (targets.Count == 1 ? "" : "s") + " but " + values.Count + " value" + (values.Count == 1 ? "" : "s"));
                init.Append("#line ").Append(d.Line).Append(" \"").Append(d.File.Replace("\\", "\\\\")).Append("\"\n");
                for (int i = 0; i < targets.Count; i++)
                {
                    var (bc, idx, t, code) = targets[i];
                    var v = Fold.Convert(values[i], t.IsChar ? Ty.Chr(t.Len) : t);
                    if (v == null) throw Err("DATA value " + (i + 1) + " doesn't fit " + t);
                    string vc = ConstCode(v);
                    // a run of the same value into consecutive elements of one array: a loop
                    int j = i;
                    if (bc != null && !t.IsChar)
                        while (j + 1 < targets.Count && targets[j + 1].baseCode == bc && targets[j + 1].index == targets[j].index + 1
                               && ConstCode(Fold.Convert(values[j + 1], t) ?? v) == vc) j++;
                    if (j - i >= 3)
                    {
                        init.Append("        for (int __k = ").Append(idx).Append("; __k <= ").Append(targets[j].index).Append("; __k++) ").Append(bc).Append("[__k] = ").Append(vc).Append(";\n");
                        i = j;
                        continue;
                    }
                    if (t.IsChar) init.Append("        ").Append(code).Append(".Assign(").Append(vc).Append(");\n");
                    else init.Append("        ").Append(code).Append(" = ").Append(vc).Append(";\n");
                }
                init.Append("#line hidden\n");
            }
        }

        /// <summary>The storage a DATA target names, as code usable from the static __Init method.</summary>
        string DataBase(Sym s, out bool raw)
        {
            raw = false;
            switch (Kind(s))
            {
                case SK.Static: return StaticField(s);
                case SK.Common: raw = true; return CommonField(s.Common);
                case SK.Equiv: raw = true; return EquivField(u, s.Equiv);
                default: throw Err(s.Name + " can't be given a value in DATA" + (s.IsDummy ? " (it's a dummy argument)" : ""));
            }
        }

        void DataTargets(Expr e, List<(string, int, Ty, string)> into)
        {
            if (e is ImpliedDo id)
            {
                var a = Fold.Convert(FoldExpr(id.E1), Ty.Int); var bnd = Fold.Convert(FoldExpr(id.E2), Ty.Int);
                var st = id.E3 == null ? new Const { T = Ty.Int, I = 1 } : Fold.Convert(FoldExpr(id.E3), Ty.Int);
                if (a == null || bnd == null || st == null || st.I == 0) throw Err("implied DO in DATA needs constant bounds");
                bool had = dataEnv.TryGetValue(id.Var, out long old);
                for (long i = a.I; st.I > 0 ? i <= bnd.I : i >= bnd.I; i += st.I)
                {
                    dataEnv[id.Var] = i;
                    foreach (var it in id.Items) DataTargets(it, into);
                }
                if (had) dataEnv[id.Var] = old; else dataEnv.Remove(id.Var);
                return;
            }
            var r = (NameRef)e;
            var s = u.Get(r.Name);
            string bse = DataBase(s, out bool raw);
            int esize = s.T.IsChar ? s.T.Len : Fold.Size(s.T);
            string ct = Cs(s.T);
            string Elem(int k)
            {
                if (!raw) return bse + (s.IsArray || s.NeedsBox ? "[" + k + "]" : "");
                int off = s.Offset + k * esize;
                if (s.T.IsChar) return "new FStr(" + bse + ", " + off + ", " + s.T.Len + ")";
                return "Storage.At<" + ct + ">(" + bse + ", " + off + ")";
            }
            string arrBase = s.IsArray && !s.T.IsChar ? (raw ? "new FArr<" + ct + ">(" + bse + ", " + s.Offset + ", " + esize + ")" : bse) : null;
            if (r.Args == null)
            {
                if (s.IsArray)
                {
                    int n = Count(s);
                    for (int k = 0; k < n; k++) into.Add((arrBase, k, s.T, Elem(k)));
                }
                else if (r.HasSub) into.Add((null, 0, SubTy(r, s), Elem(0) + SubCode(r)));
                else into.Add((null, 0, s.T, Elem(0)));
                return;
            }
            if (!s.IsArray) throw Err(r.Name + " isn't an array");
            long lin = 0, stride = 1;
            for (int i = 0; i < r.Args.Count; i++)
            {
                var c = Fold.Convert(FoldExpr(r.Args[i]), Ty.Int);
                if (c == null) throw Err("DATA subscripts must be constants");
                var dm = s.Dims[i];
                long lo = ((Const)dm.Lo).I, hi = ((Const)dm.Hi).I;
                if (c.I < lo || c.I > hi) throw Err("DATA subscript out of range for " + r.Name);
                lin += (c.I - lo) * stride;
                stride *= hi - lo + 1;
            }
            int kk = (int)lin;
            if (r.HasSub) into.Add((null, kk, SubTy(r, s), Elem(kk) + SubCode(r)));
            else into.Add((arrBase, kk, s.T, Elem(kk)));
        }

        Ty SubTy(NameRef r, Sym s)
        {
            var lo = r.Lo == null ? 1 : Fold.Convert(FoldExpr(r.Lo), Ty.Int)?.I ?? throw Err("DATA substring bounds must be constants");
            var hi = r.Hi == null ? s.T.Len : Fold.Convert(FoldExpr(r.Hi), Ty.Int)?.I ?? throw Err("DATA substring bounds must be constants");
            return Ty.Chr((int)(hi - lo + 1));
        }

        string SubCode(NameRef r)
        {
            var lo = r.Lo == null ? 1 : Fold.Convert(FoldExpr(r.Lo), Ty.Int).I;
            if (r.Hi == null) return ".Sub(" + lo + ")";
            return ".Sub(" + lo + ", " + Fold.Convert(FoldExpr(r.Hi), Ty.Int).I + ")";
        }
    }
}
