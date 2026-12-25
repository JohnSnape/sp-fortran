using System.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SpFortran.Compiler
{
    /// <summary>Turns the statements of one or more source files into program units: declarations
    /// go into each unit's symbol table, executable statements into a tree (block IF and DO
    /// become nested statement lists).</summary>
    public sealed class Parser
    {
        public readonly List<Unit> Units = new();
        public readonly Dictionary<string, TypeDef> Types = new();
        Unit typeOuter;     // while a TYPE ... END TYPE block is read: the unit it is in
        TypeDef typeCur;
        Unit u;
        Unit modOpen;   // the MODULE whose CONTAINS section we are in
        Unit hostOpen;  // the program or procedure whose internal procedures we are reading
        RawStmt rs;
        Scan sc;
        List<Stmt> cur;
        readonly Stack<(Stmt frame, List<Stmt> outer)> stack = new();
        bool seenExec;

        public void ParseFile(List<RawStmt> stmts)
        {
            foreach (var s in stmts)
            {
                rs = s;
                try { ParseStatement(); }
                catch (CompileError) { throw; }
                catch (Exception e) when (e is not CompileError)
                {
                    throw new CompileError(rs.File, rs.Line, "can't parse this statement (" + e.Message + ")");
                }
            }
            if (u != null)
            {
                rs = stmts.Count > 0 ? stmts[^1] : rs;
                throw Err("missing END statement at the end of " + u.Name);
            }
            if (hostOpen != null)
            {
                rs = stmts.Count > 0 ? stmts[^1] : rs;
                throw Err("missing END at the end of " + hostOpen.Name);
            }
            if (modOpen != null)
            {
                rs = stmts.Count > 0 ? stmts[^1] : rs;
                throw Err("missing END MODULE at the end of " + modOpen.Name);
            }
        }

        CompileError Err(string msg) => new CompileError(rs.File, rs.Line, msg);

        // ================================================================ statements

        void StartUnit(string kind, string name)
        {
            u = new Unit { Kind = kind, Name = name, File = rs.File, Line = rs.Line };
            if (hostOpen != null && (kind == "SUBROUTINE" || kind == "FUNCTION"))
            {
                u.Host = hostOpen;
                u.Uses.AddRange(hostOpen.Uses);   // what the host takes from modules, its internal procedures see too
            }
            if (modOpen != null && !u.IsModule) u.Uses.Add(new UseSpec { Module = modOpen.Name, File = rs.File, Line = rs.Line });
            Units.Add(u);
            cur = u.Body;
            stack.Clear();
            seenExec = false;
        }

        T Mark<T>(T s) where T : Stmt
        {
            s.File = rs.File;
            s.Line = rs.Line;
            return s;
        }

        void ParseStatement()
        {
            string up = rs.Text.Replace(" ", "").Replace("\t", "").ToUpperInvariant();
            sc = new Scan(rs.Text, up.StartsWith("DATA"));
            if (sc.C.Length == 0) return;

            // FORMAT keeps its text (blanks and case inside quotes and Hollerith matter)
            if (sc.StartsWith("FORMAT(") && sc.Match(6) == sc.C.Length - 1)
            {
                if (u == null) StartUnit("PROGRAM", "MAIN");
                if (rs.Label < 0) throw Err("FORMAT statement without a label");
                u.Formats[rs.Label] = FormatText(rs.Text);
                return;
            }

            if (sc.StartsWith("ENDMODULE") && IsName(sc.C.Substring(9)))
            {
                if (u != null && u.IsModule) FinishModuleSpec();
                else if (u != null || hostOpen != null) throw Err("missing END before END MODULE");
                else if (modOpen == null) throw Err("END MODULE without a MODULE");
                modOpen = null;
                return;
            }
            if (typeCur != null)
            {
                if (sc.StartsWith("ENDTYPE") && IsName(sc.C.Substring(7)))
                {
                    typeCur.Comps.AddRange(u.SymOrder.Select(n => u.Syms[n]));
                    typeCur.Defaults.AddRange(u.Data);
                    typeCur = null;
                    u = typeOuter; typeOuter = null;
                    return;
                }
                if (sc.C == "SEQUENCE") return;
                if (sc.C == "CONTAINS") throw Err("procedures bound to a type (CONTAINS in a TYPE) aren't supported");
            }
            else if (u != null && TryTypeDef()) return;
            if (sc.C == "CONTAINS")
            {
                if (u != null && u.IsModule) { FinishModuleSpec(); return; }
                if (u == null) throw Err(hostOpen != null ? "CONTAINS twice in one program unit" : "CONTAINS twice in a MODULE");
                if (u.Host != null) throw Err("an internal procedure can't contain another one");
                if (stack.Count > 0) throw Err("CONTAINS inside a DO loop or IF block");
                // the host ends here; its internal procedures follow, up to its own END
                u.Body.Add(Mark(new EndStmt { Label = rs.Label }));
                u.EndLine = rs.Line;
                hostOpen = u;
                u = null;
                return;
            }

            if (u == null && hostOpen != null && IsEnd())
            {
                hostOpen = null;
                return;
            }

            if (u == null)
            {
                if (TryHeader()) return;
                StartUnit("PROGRAM", "MAIN");
            }

            // END of the unit
            if (IsEnd())
            {
                if (stack.Count > 0)
                {
                    var f = stack.Peek().frame;
                    throw Err(f is IfBlock ? "missing END IF before END" : "missing end of DO loop (label " + ((f as DoLoop)?.Term ?? -1) + ") before END");
                }
                var e = Mark(new EndStmt { Label = rs.Label });
                u.Body.Add(e);
                u.EndLine = rs.Line;
                u = null;
                return;
            }

            if (Declaration()) return;

            seenExec = true;
            Stmt st = ParseExec(rs.Label);
            if (st != null) Add(st, rs.Label);
        }

        void Add(Stmt st, int label)
        {
            st.Label = label;
            cur.Add(st);
            if (label > 0) CloseDoLoops(label);
        }

        void CloseDoLoops(int label)
        {
            while (stack.Count > 0 && stack.Peek().frame is DoLoop d && d.Term == label)
            {
                d.EndLine = rs.Line;
                cur = stack.Pop().outer;
            }
            while (stack.Count > 0 && stack.Peek().frame is DoWhile w && w.Term == label)
            {
                w.EndLine = rs.Line;
                cur = stack.Pop().outer;
                // a DO WHILE and a DO sharing a label: keep closing
                CloseDoLoops(label);
            }
        }

        bool IsEnd()
        {
            string c = sc.C;
            if (c == "END") return true;
            foreach (var k in new[] { "ENDPROGRAM", "ENDSUBROUTINE", "ENDFUNCTION", "ENDBLOCKDATA" })
                if (c.StartsWith(k) && IsName(c.Substring(k.Length))) return true;
            return false;
        }

        static bool IsName(string s)
        {
            if (s.Length == 0) return true;
            if (!char.IsLetter(s[0])) return false;
            foreach (char ch in s) if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '$') return false;
            return true;
        }

        /// <summary>PROGRAM, SUBROUTINE, FUNCTION, BLOCK DATA headers.</summary>
        bool TryHeader()
        {
            if (sc.StartsWith("MODULE") && sc.C.Length > 6 && IsName(sc.C.Substring(6)) && !sc.C.StartsWith("MODULEPROCEDURE"))
            {
                if (modOpen != null) throw Err("a MODULE can't contain another MODULE");
                string mname = sc.C.Substring(6);
                StartUnit("BLOCKDATA", mname);
                u.IsModule = true;
                modOpen = u;
                return true;
            }
            if (sc.StartsWith("PROGRAM") && IsName(sc.C.Substring(7)))
            {
                StartUnit("PROGRAM", sc.C.Length > 7 ? sc.C.Substring(7) : "MAIN");
                return true;
            }
            if (sc.StartsWith("BLOCKDATA") && IsName(sc.C.Substring(9)))
            {
                StartUnit("BLOCKDATA", sc.C.Length > 9 ? sc.C.Substring(9) : "BLOCKDATA");
                return true;
            }
            int start = sc.P;
            bool recursive = false;
            if (sc.StartsWith("RECURSIVE") && (sc.Peek(9) == 'F' || sc.Peek(9) == 'S' || char.IsLetter(sc.Peek(9))))
            {
                sc.P += 9;
                recursive = true;
            }
            if (sc.StartsWith("SUBROUTINE") && char.IsLetter(sc.Peek(10)))
            {
                sc.P += 10;
                string name = Ident();
                StartUnit("SUBROUTINE", name);
                u.Recursive = recursive;
                DummyList();
                return true;
            }
            int save = sc.P;
            Ty t = Ty.None;
            bool typed = false;
            if (!sc.StartsWith("FUNCTION"))
            {
                if (!TypeKeyword(out t)) { sc.P = start; return false; }
                typed = true;
            }
            if (sc.StartsWith("FUNCTION") && char.IsLetter(sc.Peek(8)))
            {
                sc.P += 8;
                string name = Ident();
                if (sc.Peek() != '(') { sc.P = start; return false; }
                StartUnit("FUNCTION", name);
                u.Recursive = recursive;
                u.FuncTyped = typed;
                u.FuncType = t;
                DummyList();
                return true;
            }
            sc.P = start;
            return false;
        }

        /// <summary>At CONTAINS or END MODULE: the module's variables become one COMMON block.</summary>
        void FinishModuleSpec()
        {
            var names = new List<string>();
            foreach (var n in u.SymOrder)
            {
                var s = u.Syms[n];
                if (s.IsParam || s.External || s.Intrinsic || s.StmtFunc != null || s.Common != null) continue;
                names.Add(n);
            }
            if (names.Count > 0)
            {
                u.ModBlock = "__MOD_" + u.Name;
                foreach (var n in names) { u.Syms[n].Common = u.ModBlock; u.Syms[n].ModOrig = n; }
                u.Commons.Add((u.ModBlock, names));
            }
            u.EndLine = rs.Line;
            u = null;
            stack.Clear();
        }

        /// <summary>USE module [, ONLY: list] / USE module, local => name, ...</summary>
        bool TryUse()
        {
            int save = sc.P;
            if (!sc.StartsWith("USE") || !char.IsLetter(sc.Peek(3))) return false;
            sc.P += 3;
            string m = Ident();
            if (!sc.AtEnd && sc.Peek() != ',') { sc.P = save; return false; }
            var us = new UseSpec { Module = m, File = rs.File, Line = rs.Line };
            if (AcceptOp(","))
            {
                if (sc.Accept("ONLY")) { Expect(":"); us.Only = true; }
                if (!sc.AtEnd)
                {
                    do
                    {
                        string a = Ident();
                        if (AcceptOp("=>")) { string b = Ident(); us.Items.Add((a, b)); }
                        else us.Items.Add((a, a));
                    } while (AcceptOp(","));
                }
            }
            ExpectEnd();
            u.Uses.Add(us);
            return true;
        }

        void DummyList()
        {
            if (sc.AtEnd) return;
            Expect("(");
            if (sc.Peek() != ')')
            {
                do
                {
                    if (sc.Peek() == '*') { sc.P++; u.Args.Add("*"); continue; }
                    string a = Ident();
                    var s = u.Get(a);
                    s.DummyIndex = u.Args.Count;
                    u.Args.Add(a);
                } while (AcceptOp(","));
            }
            Expect(")");
            if (u.Kind == "FUNCTION" && sc.StartsWith("RESULT("))
            {
                sc.P += 6;
                Expect("(");
                string rn = Ident();
                Expect(")");
                if (rn == u.Name) throw Err("the RESULT name must differ from the function name");
                u.Res = rn;
                u.Get(rn);
            }
            if (!sc.AtEnd) throw Err("unexpected text after the argument list");
        }

        // ================================================================ declarations

        bool Declaration()
        {
            int save = sc.P;
            if (sc.StartsWith("IMPLICIT")) { sc.P += 8; Implicit(); return true; }
            if (TryUse()) return true;
            if ((sc.StartsWith("PUBLIC") || sc.StartsWith("PRIVATE")) && sc.TopLevel('=', 0) < 0 && (sc.C == "PUBLIC" || sc.C == "PRIVATE" || sc.Peek(sc.StartsWith("PUBLIC") ? 6 : 7) == ':' || char.IsLetter(sc.Peek(sc.StartsWith("PUBLIC") ? 6 : 7))))
            {
                // everything in a module is visible to its users; PUBLIC and PRIVATE are accepted and ignored
                sc.P = sc.C.Length;
                return true;
            }
            if (sc.StartsWith("DIMENSION") && char.IsLetter(sc.Peek(9))) { sc.P += 9; DeclList(Ty.None, false); return true; }
            if (sc.StartsWith("PARAMETER(")) { sc.P += 9; Parameter(); return true; }
            if (sc.StartsWith("COMMON") && (sc.Peek(6) == '/' || char.IsLetter(sc.Peek(6))) && sc.TopLevel('=', 0) < 0) { sc.P += 6; Common(); return true; }
            if (sc.StartsWith("EQUIVALENCE(")) { sc.P += 11; Equivalence(); return true; }
            if (sc.StartsWith("EXTERNAL") && char.IsLetter(sc.Peek(8)) && sc.TopLevel('=', 0) < 0)
            {
                sc.P += 8;
                do { string n = Ident(); u.Get(n).External = true; u.Externals.Add(n); } while (AcceptOp(","));
                return true;
            }
            if (sc.StartsWith("INTRINSIC") && char.IsLetter(sc.Peek(9)) && sc.TopLevel('=', 0) < 0)
            {
                sc.P += 9;
                do { u.Get(Ident()).Intrinsic = true; } while (AcceptOp(","));
                return true;
            }
            if (sc.StartsWith("SAVE") && sc.TopLevel('=', 0) < 0 && (sc.C.Length == 4 || char.IsLetter(sc.Peek(4)) || sc.Peek(4) == '/'))
            {
                sc.P += 4;
                if (sc.AtEnd) { u.SaveAll = true; return true; }
                do
                {
                    if (AcceptOp("/")) { string b = Ident(); Expect("/"); MarkCommonSaved(b); }
                    else u.Get(Ident()).Save = true;
                } while (AcceptOp(","));
                return true;
            }
            if (sc.StartsWith("DATA") && sc.TopLevel('=', 0) < 0 && (char.IsLetter(sc.Peek(4)) || sc.Peek(4) == '('))
            {
                sc.P += 4;
                Data();
                return true;
            }
            if (sc.StartsWith("NAMELIST") && sc.Peek(8) == '/' && sc.TopLevel('=', 0) < 0)
            {
                sc.P += 8;
                while (sc.Peek() == '/')
                {
                    sc.P++;
                    string nl = Ident();
                    Expect("/");
                    if (!u.Namelists.TryGetValue(nl, out var list)) u.Namelists[nl] = list = new List<string>();
                    do { string v = Ident(); u.Get(v); list.Add(v); } while (AcceptOp(",") && sc.Peek() != '/');
                }
                return true;
            }
            if (sc.StartsWith("ENTRY") && char.IsLetter(sc.Peek(5)) && sc.TopLevel('=', 0) < 0)
            {
                if (u.Kind != "SUBROUTINE" && u.Kind != "FUNCTION") throw Err("ENTRY is only allowed in a SUBROUTINE or FUNCTION");
                if (stack.Count > 0) throw Err("ENTRY can't be inside a DO loop or IF block");
                sc.P += 5;
                var e = Mark(new EntryStmt { Name = Ident(), Label = rs.Label });
                if (AcceptOp("("))
                {
                    if (!AcceptOp(")"))
                    {
                        do
                        {
                            if (sc.Peek() == '*') { sc.P++; e.Args.Add("*"); continue; }
                            string a = Ident();
                            var s = u.Get(a);
                            if (s.DummyIndex < 0) s.DummyIndex = 1000 + u.Entries.Count * 100 + e.Args.Count;
                            e.Args.Add(a);
                        } while (AcceptOp(","));
                        Expect(")");
                    }
                }
                ExpectEnd();
                e.No = u.Entries.Count + 1;
                u.Entries.Add(e);
                cur.Add(e);
                seenExec = true;
                return true;
            }

            // statement function: NAME(a, b) = expr, before the first executable statement
            if (!seenExec && char.IsLetter(sc.Peek()) && !sc.C.Contains("::"))
            {
                int eq = sc.TopLevel('=', 0);
                if (eq > 0 && sc.TopLevel(',', eq) < 0)
                {
                    int p0 = sc.P;
                    string name = Ident();
                    if (sc.Peek() == '(' && sc.Match(sc.P) == eq - 1 && (!u.Has(name) || !u.Syms[name].IsArray))
                    {
                        var args = new List<string>();
                        sc.P++;
                        bool ok = true;
                        if (sc.Peek() != ')')
                        {
                            do
                            {
                                if (!char.IsLetter(sc.Peek())) { ok = false; break; }
                                args.Add(Ident());
                            } while (AcceptOp(","));
                        }
                        if (ok && AcceptOp(")") && AcceptOp("="))
                        {
                            var sym = u.Get(name);
                            sym.StmtFunc = new StmtFunc { Args = args, Body = ParseExpr(), File = rs.File, Line = rs.Line };
                            ExpectEnd();
                            return true;
                        }
                    }
                    sc.P = p0;
                    return false;
                }
            }

            // type declarations
            if (sc.TopLevel('=', 0) < 0 || sc.StartsWith("CHARACTER") || sc.StartsWith("INTEGER") || sc.StartsWith("REAL") || sc.StartsWith("LOGICAL") || sc.StartsWith("TYPE("))
            {
                int eqp = sc.TopLevel('=', 0);
                if (eqp >= 0 && sc.TopLevel(',', eqp) < 0 && !sc.C.Contains("::")) { sc.P = save; return false; }
                if (TypeKeyword(out Ty t))
                {
                    if (sc.StartsWith("FUNCTION")) throw Err("FUNCTION statement in the middle of a program unit (missing END?)");
                    var at = new Attr();
                    while (AcceptOp(","))
                    {
                        string an = Ident();
                        switch (an)
                        {
                            case "PARAMETER": at.Param = true; break;
                            case "DIMENSION": at.Dims = Dims(); break;
                            case "SAVE": at.Save = true; break;
                            case "ALLOCATABLE": at.Alloc = true; break;
                            case "INTENT": Expect("("); Ident(); Expect(")"); break;
                            case "OPTIONAL": case "PUBLIC": case "PRIVATE": case "EXTERNAL": case "INTRINSIC": break;
                            default: throw Err(an + " isn't supported");
                        }
                    }
                    if (sc.StartsWith("::")) sc.P += 2;
                    DeclList(t, true, at);
                    return true;
                }
            }
            sc.P = save;
            return false;
        }

        void MarkCommonSaved(string block) { /* COMMON blocks are static anyway */ }

        /// <summary>INTEGER[*n] REAL[*n] DOUBLE PRECISION COMPLEX[*n] DOUBLE COMPLEX LOGICAL[*n] CHARACTER[*len] BYTE.</summary>
        bool TypeKeyword(out Ty t)
        {
            t = Ty.None;
            int save = sc.P;
            if (sc.StartsWith("TYPE(") && !sc.C.StartsWith("TYPE(*)")) { sc.P += 5; string tn = Ident(); Expect(")"); t = Ty.Derived(tn); return Ok(); }
            if (sc.Accept("DOUBLEPRECISION")) { t = Ty.Dbl; return true; }
            if (sc.Accept("DOUBLECOMPLEX")) { t = Ty.DCplx; return true; }
            if (sc.Accept("BYTE")) { t = new Ty(BT.Int1); return true; }
            if (sc.Accept("INTEGER")) { t = Ty.Int; int n = StarLen(); if (n > 0) t = n switch { 1 => new Ty(BT.Int1), 2 => new Ty(BT.Int2), 4 => Ty.Int, 8 => new Ty(BT.Int8), _ => throw Err("INTEGER*" + n + " isn't a known size") }; return Ok(); }
            if (sc.Accept("REAL")) { t = Ty.Real; int n = StarLen(); if (n > 0) t = n switch { 4 => Ty.Real, 8 => Ty.Dbl, 16 => throw Err("REAL*16 isn't supported"), _ => throw Err("REAL*" + n + " isn't a known size") }; return Ok(); }
            if (sc.Accept("COMPLEX")) { t = Ty.Cplx; int n = StarLen(); if (n > 0) t = n switch { 8 => Ty.Cplx, 16 => Ty.DCplx, _ => throw Err("COMPLEX*" + n + " isn't a known size") }; return Ok(); }
            if (sc.Accept("LOGICAL")) { t = Ty.Log; int n = StarLen(); if (n > 0) t = n switch { 1 => new Ty(BT.Log1), 2 => new Ty(BT.Log2), 4 => Ty.Log, _ => throw Err("LOGICAL*" + n + " isn't a known size") }; return Ok(); }
            if (sc.Accept("CHARACTER"))
            {
                t = Ty.Chr(1);
                if (sc.Peek() == '*') { sc.P++; t = CharLen(); }
                else if (sc.Peek() == '(' && (sc.StartsWith("(LEN=") || sc.StartsWith("(*)") || char.IsDigit(sc.Peek(1))))
                {
                    // Fortran 90: CHARACTER(LEN=20), CHARACTER(20), CHARACTER(LEN=*)
                    sc.P++;
                    sc.Accept("LEN=");
                    if (sc.Peek() == '*') { sc.P++; Expect(")"); t = Ty.Chr(-1); }
                    else
                    {
                        var e = ParseExpr();
                        Expect(")");
                        t = e is Const c && c.T.IsInt ? Ty.Chr((int)c.I) : new Ty(BT.Char, 0) { LenExpr = e };
                    }
                }
                return Ok();
            }
            return false;
            bool Ok()
            {
                // the keyword must be followed by a name (or "FUNCTION", ",", "::")
                if (sc.AtEnd) { sc.P = save; return false; }
                return true;
            }
        }

        int StarLen()
        {
            if (sc.Peek() == '(' && (char.IsDigit(sc.Peek(1)) || sc.StartsWith("(KIND=")))
            {
                // Fortran 90 kind: REAL(8), INTEGER(KIND=4)
                sc.P++;
                if (sc.Accept("KIND=")) { }
                int k = sc.Digits();
                if (k < 0) throw Err("expected a kind number");
                Expect(")");
                return k;
            }
            if (sc.Peek() != '*') return 0;
            sc.P++;
            if (sc.Peek() == '(') { sc.P++; int n = sc.Digits(); Expect(")"); return n; }
            int d = sc.Digits();
            if (d < 0) throw Err("expected a size after *");
            return d;
        }

        /// <summary>The length after CHARACTER* or name*: digits, (*), or (expression).</summary>
        Ty CharLen()
        {
            if (sc.Peek() == '(')
            {
                if (sc.Peek(1) == '*' && sc.Peek(2) == ')') { sc.P += 3; return Ty.Chr(-1); }
                sc.P++;
                var e = ParseExpr();
                Expect(")");
                if (e is Const c && c.T.IsInt) return Ty.Chr((int)c.I);
                return new Ty(BT.Char, 0) { LenExpr = e };
            }
            int d = sc.Digits();
            if (d < 0) throw Err("expected a CHARACTER length");
            return Ty.Chr(d);
        }

        sealed class Attr { public bool Param, Save, Alloc; public List<Dim> Dims; }

        void DeclList(Ty t, bool typed, Attr at = null)
        {
            do
            {
                string name = Ident();
                var s = u.Get(name);
                Ty mine = t;
                if (typed && sc.Peek() == '*')
                {
                    sc.P++;
                    if (t.IsChar) mine = CharLen();
                    else
                    {
                        int n = sc.Peek() == '(' ? ParenDigits() : sc.Digits();
                        mine = SizedLike(t, n);
                    }
                }
                if (sc.Peek() == '(')
                {
                    if (s.IsArray) throw Err(name + " is already an array");
                    s.Dims = Dims();
                }
                else if (at != null && at.Dims != null) s.Dims = at.Dims;
                if (typed && sc.Peek() == '*' && t.IsChar) { sc.P++; mine = CharLen(); }
                if (typed)
                {
                    if (s.Typed && s.DummyIndex < 0 && name != u.Name) throw Err(name + " already has a type");
                    s.T = mine;
                    s.Typed = true;
                    s.DeclFile = rs.File; s.DeclLine = rs.Line;
                }
                if (at != null && at.Save) s.Save = true;
                if (at != null && at.Alloc)
                {
                    if (s.Dims == null || s.Dims.Any(q => !q.Deferred)) throw Err(name + " is ALLOCATABLE, so its dimensions are written (:) or (:,:)");
                    if (t.IsChar) throw Err("allocatable CHARACTER arrays aren't supported");
                    if (t.IsDeriv) throw Err("allocatable arrays of derived type aren't supported");
                    s.Alloc = true;
                }
                else if (s.Dims != null && s.Dims.Any(q => q.Deferred)) throw Err(name + " has (:) bounds but isn't ALLOCATABLE (assumed-shape arrays aren't supported)");
                if (sc.Peek() == '=' && !sc.StartsWith("=="))
                {
                    sc.P++;
                    if (t.IsDeriv) throw Err("an initial value for a derived-type variable isn't supported; assign it in the code");
                    var init = ParseExpr();
                    if (at != null && at.Param)
                    {
                        s.IsParam = true; s.ParamExpr = init;
                        s.DeclFile = rs.File; s.DeclLine = rs.Line;
                    }
                    else
                    {
                        var d = new DataStmt { File = rs.File, Line = rs.Line };
                        d.Targets.Add(new NameRef { Name = name });
                        d.Values.Add((null, init));
                        u.Data.Add(d);
                    }
                }
                else if (at != null && at.Param) throw Err(name + " is a PARAMETER and needs a value");
                if (sc.Peek() == '/')
                {
                    // INTEGER X /5/ (DEC extension): like DATA
                    sc.P++;
                    var d = new DataStmt { File = rs.File, Line = rs.Line };
                    d.Targets.Add(new NameRef { Name = name });
                    DataValues(d);
                    u.Data.Add(d);
                }
            } while (AcceptOp(","));
            ExpectEnd();
        }

        int ParenDigits() { sc.P++; int n = sc.Digits(); Expect(")"); return n; }

        Ty SizedLike(Ty t, int n)
        {
            if (t.IsInt) return n switch { 1 => new Ty(BT.Int1), 2 => new Ty(BT.Int2), 4 => Ty.Int, 8 => new Ty(BT.Int8), _ => throw Err("bad INTEGER size") };
            if (t.IsReal) return n switch { 4 => Ty.Real, 8 => Ty.Dbl, _ => throw Err("bad REAL size") };
            if (t.IsCplx) return n switch { 8 => Ty.Cplx, 16 => Ty.DCplx, _ => throw Err("bad COMPLEX size") };
            if (t.IsLog) return n switch { 1 => new Ty(BT.Log1), 2 => new Ty(BT.Log2), 4 => Ty.Log, _ => throw Err("bad LOGICAL size") };
            throw Err("bad size");
        }

        List<Dim> Dims()
        {
            Expect("(");
            var dims = new List<Dim>();
            do
            {
                var d = new Dim();
                if (sc.Peek() == ':' && (sc.Peek(1) == ',' || sc.Peek(1) == ')')) { sc.P++; d.Deferred = true; }
                else if (sc.Peek() == '*') { sc.P++; d.Lo = One(); d.Hi = null; }
                else
                {
                    var a = ParseExpr();
                    if (AcceptOp(":"))
                    {
                        d.Lo = a;
                        if (sc.Peek() == '*') { sc.P++; d.Hi = null; }
                        else d.Hi = ParseExpr();
                    }
                    else { d.Lo = One(); d.Hi = a; }
                }
                dims.Add(d);
            } while (AcceptOp(","));
            Expect(")");
            if (dims.Count > 7) throw Err("more than 7 dimensions");
            return dims;
        }

        static Const One() => new Const { T = Ty.Int, I = 1 };

        void Implicit()
        {
            if (sc.Accept("NONE")) { u.ImplicitNone = true; for (int i = 0; i < 26; i++) u.Implicit[i] = Ty.None; ExpectEnd(); return; }
            do
            {
                if (!TypeKeyword(out Ty t)) throw Err("expected a type in IMPLICIT");
                Expect("(");
                do
                {
                    char a = Letter();
                    char b = a;
                    if (AcceptOp("-")) b = Letter();
                    for (char c = a; c <= b; c++) u.Implicit[c - 'A'] = t;
                } while (AcceptOp(","));
                Expect(")");
            } while (AcceptOp(","));
            ExpectEnd();
        }

        char Letter()
        {
            char c = sc.Peek();
            if (c < 'A' || c > 'Z') throw Err("expected a letter in IMPLICIT");
            sc.P++;
            return c;
        }

        void Parameter()
        {
            Expect("(");
            do
            {
                string name = Ident();
                Expect("=");
                var s = u.Get(name);
                s.IsParam = true;
                s.ParamExpr = ParseExpr();
                s.DeclFile = rs.File; s.DeclLine = rs.Line;
            } while (AcceptOp(","));
            Expect(")");
            ExpectEnd();
        }

        void Common()
        {
            string block = "";
            bool first = true;
            for (; ; )
            {
                if (sc.Peek() == '/')
                {
                    sc.P++;
                    if (sc.Peek() == '/') { sc.P++; block = ""; }
                    else { block = Ident(); Expect("/"); }
                }
                else if (!first && sc.AtEnd) break;
                var names = new List<string>();
                do
                {
                    if (sc.Peek() == '/') break;
                    string n = Ident();
                    var s = u.Get(n);
                    if (s.Common != null) throw Err(n + " is already in COMMON /" + s.Common + "/");
                    s.Common = block;
                    if (sc.Peek() == '(') s.Dims = Dims();
                    names.Add(n);
                } while (AcceptOp(","));
                var ex = u.Commons.Find(c => c.block == block);
                if (ex.names != null) ex.names.AddRange(names);
                else u.Commons.Add((block, names));
                first = false;
                if (sc.AtEnd) break;
                if (sc.Peek() != '/') throw Err("unexpected text in COMMON");
            }
        }

        void Equivalence()
        {
            do
            {
                Expect("(");
                var group = new List<NameRef>();
                do
                {
                    var e = Primary() as NameRef;
                    if (e == null) throw Err("expected a variable in EQUIVALENCE");
                    group.Add(e);
                } while (AcceptOp(","));
                Expect(")");
                if (group.Count < 2) throw Err("EQUIVALENCE needs at least two names");
                u.Equivs.Add(group);
            } while (AcceptOp(","));
            ExpectEnd();
        }

        void Data()
        {
            for (; ; )
            {
                var d = new DataStmt { File = rs.File, Line = rs.Line };
                do d.Targets.Add(DataTarget()); while (AcceptOp(","));
                Expect("/");
                DataValues(d);
                u.Data.Add(d);
                AcceptOp(",");
                if (sc.AtEnd) break;
            }
        }

        Expr DataTarget()
        {
            if (sc.Peek() == '(')
            {
                sc.P++;
                var items = new List<Expr>();
                for (; ; )
                {
                    items.Add(DataTarget());
                    Expect(",");
                    if (char.IsLetter(sc.Peek()))
                    {
                        int p0 = sc.P;
                        string v = Ident();
                        if (AcceptOp("="))
                        {
                            var id = new ImpliedDo { Items = items, Var = v, E1 = ParseExpr() };
                            Expect(",");
                            id.E2 = ParseExpr();
                            if (AcceptOp(",")) id.E3 = ParseExpr();
                            Expect(")");
                            return id;
                        }
                        sc.P = p0;
                    }
                }
            }
            var e = Primary();
            if (e is not NameRef) throw Err("expected a variable in DATA");
            return e;
        }

        /// <summary>Values up to the closing slash: [r*]constant, ...</summary>
        void DataValues(DataStmt d)
        {
            do
            {
                Expr rep = null;
                Expr v = DataConst();
                if (AcceptOp("*"))
                {
                    rep = v;
                    v = DataConst();
                }
                d.Values.Add((rep, v));
            } while (AcceptOp(","));
            Expect("/");
        }

        Expr DataConst()
        {
            bool neg = false;
            if (AcceptOp("-")) neg = true;
            else AcceptOp("+");
            Expr e;
            if (sc.Peek() == '(')
            {
                // complex constant
                sc.P++;
                var re = DataConst();
                Expect(",");
                var im = DataConst();
                Expect(")");
                e = new Binary { Op = "CMPLX", A = re, B = im };
            }
            else e = Primary();
            return neg ? new Unary { Op = "-", X = e } : e;
        }

        // ================================================================ executable statements

        string pendingName;

        /// <summary>True when the statement is the keyword alone, or the keyword and a construct name (END DO name).</summary>
        bool IsKw(string kw)
        {
            if (sc.C == kw) return true;
            return sc.StartsWith(kw) && sc.TopLevel('=', 0) < 0 && char.IsLetter(sc.Peek(kw.Length)) && IsName(sc.C.Substring(kw.Length));
        }

        Stmt ParseExec(int label)
        {
            // a construct name:  outer: DO ...
            pendingName = null;
            if (char.IsLetter(sc.Peek()))
            {
                int p0 = sc.P;
                string nm = Ident();
                if (sc.Peek() == ':' && sc.Peek(1) != ':' && (sc.StartsWith(":DO") || sc.StartsWith(":IF(") || sc.StartsWith(":SELECTCASE(")))
                {
                    sc.P++;
                    pendingName = nm;
                }
                else sc.P = p0;
            }
            // WHERE and FORALL (a name followed by ( ... ) and then = is an array assignment instead)
            if ((sc.StartsWith("WHERE(") || sc.StartsWith("FORALL(")) && !(sc.C.Length > 0 && AssignAfterParen()))
            {
                bool where = sc.StartsWith("WHERE");
                sc.P += where ? 6 : 7;
                if (where)
                {
                    var mask = ParseExpr();
                    Expect(")");
                    var wb = Mark(new WhereBlock());
                    var wbody = new List<Stmt>();
                    wb.Arms.Add((mask, wbody));
                    if (sc.AtEnd)
                    {
                        Add(wb, label);
                        stack.Push((wb, cur));
                        cur = wbody;
                        return null;
                    }
                    var one = ParseExec(-1);
                    if (one is not AssignStmt) throw Err("WHERE (...) can only be followed by an assignment");
                    one.File = rs.File; one.Line = rs.Line;
                    wbody.Add(one);
                    wb.EndLine = rs.Line;
                    return wb;
                }
                var fb = Mark(new ForallBlock());
                for (; ; )
                {
                    int p1 = sc.P;
                    var tk = sc.Next();
                    if (tk.K == TK.Ident && sc.Peek() == '=' && sc.Peek(1) != '=')
                    {
                        sc.P++;
                        var lo = ParseExpr();
                        Expect(":");
                        var hi = ParseExpr();
                        Expr st = null;
                        if (AcceptOp(":")) st = ParseExpr();
                        var isy = u.Get(tk.S);
                        if (!isy.Typed && !isy.IsParam) { isy.T = Ty.Int; isy.Typed = true; }   // an undeclared index is a default INTEGER, as in Fortran 2003
                        fb.Idx.Add((tk.S, lo, hi, st));
                    }
                    else
                    {
                        sc.P = p1;
                        if (fb.Idx.Count == 0) throw Err("FORALL needs an index: FORALL (I = 1:N)");
                        fb.Mask = ParseExpr();
                        break;
                    }
                    if (!AcceptOp(",")) break;
                }
                Expect(")");
                if (sc.AtEnd)
                {
                    Add(fb, label);
                    stack.Push((fb, cur));
                    cur = fb.Body;
                    return null;
                }
                var f1 = ParseExec(-1);
                if (f1 is not AssignStmt) throw Err("FORALL (...) can only be followed by an assignment");
                f1.File = rs.File; f1.Line = rs.Line;
                fb.Body.Add(f1);
                fb.EndLine = rs.Line;
                return fb;
            }
            if (sc.StartsWith("ELSEWHERE") && (stack.Count > 0 && stack.Peek().frame is WhereBlock))
            {
                var wb = (WhereBlock)stack.Peek().frame;
                if (wb.Else != null) throw Err("ELSEWHERE after the last ELSEWHERE");
                sc.P += 9;
                if (sc.Peek() == '(')
                {
                    sc.P++;
                    var mask = ParseExpr();
                    Expect(")");
                    ExpectEnd();
                    var body = new List<Stmt>();
                    wb.Arms.Add((mask, body));
                    cur = body;
                }
                else
                {
                    ExpectEnd();
                    wb.Else = new List<Stmt>();
                    cur = wb.Else;
                }
                return null;
            }
            if (IsKw("ENDWHERE") || IsKw("ENDFORALL"))
            {
                bool w = sc.StartsWith("ENDWHERE");
                if (stack.Count == 0 || !(w ? stack.Peek().frame is WhereBlock : stack.Peek().frame is ForallBlock)) throw Err(w ? "END WHERE without WHERE" : "END FORALL without FORALL");
                var f = stack.Peek().frame;
                if (f is WhereBlock wk) wk.EndLine = rs.Line; else ((ForallBlock)f).EndLine = rs.Line;
                cur = stack.Pop().outer;
                return null;
            }
            // IF
            if (sc.StartsWith("IF("))
            {
                int close = sc.Match(sc.P + 2);
                if (close < 0) throw Err("missing ) in IF");
                char after = close + 1 < sc.C.Length ? sc.C[close + 1] : '\0';
                if (after != '=')
                {
                    sc.P += 3;
                    var cond = ParseExpr();
                    Expect(")");
                    if (sc.Rest == "THEN")
                    {
                        var ib = Mark(new IfBlock());
                        var body = new List<Stmt>();
                        ib.Arms.Add((cond, body, rs.File, rs.Line));
                        Add(ib, label);
                        stack.Push((ib, cur));
                        cur = body;
                        return null;
                    }
                    if (char.IsDigit(sc.Peek()))
                    {
                        var ai = Mark(new ArithIf { X = cond });
                        ai.Neg = Label();
                        Expect(","); ai.Zero = Label();
                        if (AcceptOp(",")) ai.Pos = Label(); else ai.Pos = ai.Zero; // two-way IF (old extension)
                        ExpectEnd();
                        return ai;
                    }
                    if (sc.AtEnd) throw Err("nothing after IF (...)");
                    var then = ParseExec(-1);
                    if (then == null || then is DoLoop || then is DoWhile || then is IfBlock || then is EndStmt || then is ForallBlock)
                        throw Err("this statement can't follow a logical IF");
                    then.File = rs.File; then.Line = rs.Line;
                    return Mark(new LogicalIf { Cond = cond, Then = then });
                }
            }
            if (sc.StartsWith("ELSEIF("))
            {
                var ib = TopIf("ELSE IF");
                sc.P += 7;
                var cond = ParseExpr();
                Expect(")");
                if (!sc.Accept("THEN") || !(sc.AtEnd || IsName(sc.Rest))) throw Err("ELSE IF (...) must end with THEN");
                var body = new List<Stmt>();
                ib.Arms.Add((cond, body, rs.File, rs.Line));
                cur = body;
                return null;
            }
            if (IsKw("ELSE"))
            {
                var ib = TopIf("ELSE");
                if (ib.Else != null) throw Err("two ELSEs in one IF block");
                ib.Else = new List<Stmt>();
                ib.ElseFile = rs.File; ib.ElseLine = rs.Line;
                cur = ib.Else;
                return null;
            }
            if (IsKw("ENDIF"))
            {
                var ib = TopIf("END IF");
                ib.EndLine = rs.Line;
                cur = stack.Pop().outer;
                if (label > 0)
                {
                    // a label on END IF: the jump target is just after the block
                    var c = Mark(new ContinueStmt());
                    Add(c, label);
                }
                return null;
            }
            if (IsKw("ENDDO"))
            {
                if (stack.Count == 0 || stack.Peek().frame is not (DoLoop or DoWhile)) throw Err("END DO without DO");
                var f = stack.Peek().frame;
                if (label > 0)
                {
                    var c = Mark(new ContinueStmt { Label = label });
                    cur.Add(c);
                }
                if (f is DoLoop d) d.EndLine = rs.Line; else ((DoWhile)f).EndLine = rs.Line;
                cur = stack.Pop().outer;
                if (label > 0) CloseDoLoops(label);
                return null;
            }

            // assignment (anything with a top-level = and no top-level comma after it)
            int eq = sc.TopLevel('=', sc.P);
            if (eq > 0 && sc.TopLevel(',', eq) < 0 && !sc.StartsWith("DOWHILE("))
            {
                var lhs = Primary();
                if (lhs is not NameRef) throw Err("can't assign to this");
                Expect("=");
                var rhs = ParseExpr();
                ExpectEnd();
                return Mark(new AssignStmt { Lhs = lhs, Rhs = rhs });
            }

            if (sc.Rest == "EXIT" || sc.Rest == "CYCLE" || (sc.StartsWith("EXIT") || sc.StartsWith("CYCLE")) && IsName(sc.Rest.Substring(sc.StartsWith("EXIT") ? 4 : 5)))
            {
                bool cyc = sc.StartsWith("CYCLE");
                sc.P += cyc ? 5 : 4;
                var ex = Mark(new ExitStmt { Cycle = cyc });
                if (!sc.AtEnd) ex.Name = Ident();
                ExpectEnd();
                return ex;
            }

            // SELECT CASE (built as an IF block)
            if (sc.StartsWith("SELECTCASE("))
            {
                sc.P += 10;
                Expect("(");
                var sel = ParseExpr();
                Expect(")");
                ExpectEnd();
                var sb = Mark(new IfBlock { IsSelect = true, SelExpr = sel });
                Add(sb, label);
                stack.Push((sb, cur));
                cur = new List<Stmt>();    // nothing may stand between SELECT CASE and the first CASE
                return null;
            }
            if (sc.StartsWith("CASEDEFAULT") || sc.StartsWith("CASE("))
            {
                if (stack.Count == 0 || stack.Peek().frame is not IfBlock sib || !sib.IsSelect) throw Err("CASE without SELECT CASE");
                if (sc.StartsWith("CASEDEFAULT"))
                {
                    if (sib.Else != null) throw Err("two CASE DEFAULT in one SELECT CASE");
                    sib.Else = new List<Stmt>();
                    sib.ElseFile = rs.File; sib.ElseLine = rs.Line;
                    cur = sib.Else;
                    return null;
                }
                sc.P += 4;
                Expect("(");
                Expr cond = null;
                do
                {
                    Expr item;
                    if (sc.Peek() == ':')
                    {
                        sc.P++;
                        item = new Binary { Op = "LE", A = sib.SelExpr, B = ParseExpr() };
                    }
                    else
                    {
                        var lo = ParseExpr();
                        if (AcceptOp(":"))
                        {
                            if (sc.Peek() == ',' || sc.Peek() == ')') item = new Binary { Op = "GE", A = sib.SelExpr, B = lo };
                            else item = new Binary { Op = "AND", A = new Binary { Op = "GE", A = sib.SelExpr, B = lo }, B = new Binary { Op = "LE", A = sib.SelExpr, B = ParseExpr() } };
                        }
                        else item = new Binary { Op = "EQ", A = sib.SelExpr, B = lo };
                    }
                    cond = cond == null ? item : new Binary { Op = "OR", A = cond, B = item };
                } while (AcceptOp(","));
                Expect(")");
                if (!sc.AtEnd && !IsName(sc.Rest)) throw Err("unexpected '" + Shorten(sc.Rest) + "'");
                var body = new List<Stmt>();
                sib.Arms.Add((cond, body, rs.File, rs.Line));
                cur = body;
                return null;
            }
            if (IsKw("ENDSELECT"))
            {
                if (stack.Count == 0 || stack.Peek().frame is not IfBlock sib || !sib.IsSelect) throw Err("END SELECT without SELECT CASE");
                sib.EndLine = rs.Line;
                if (sib.Arms.Count == 0)
                {
                    sib.Arms.Add((new Const { T = Ty.Log, L = sib.Else != null }, sib.Else ?? new List<Stmt>(), rs.File, rs.Line));
                    sib.Else = null;
                }
                cur = stack.Pop().outer;
                if (label > 0) Add(Mark(new ContinueStmt()), label);
                return null;
            }

            // a bare DO: loops until EXIT
            if (sc.C == "DO")
            {
                var forever = Mark(new DoWhile { Cond = new Const { T = Ty.Log, L = true }, Name = pendingName });
                Add(forever, label);
                stack.Push((forever, cur));
                cur = forever.Body;
                return null;
            }

            // DO
            if (sc.StartsWith("DO"))
            {
                int save = sc.P;
                sc.P += 2;
                int term = sc.Digits();
                AcceptOp(",");
                if (sc.Accept("WHILE("))
                {
                    sc.P--;
                    Expect("(");
                    var dw = Mark(new DoWhile { Cond = ParseExpr(), Term = term, Name = pendingName });
                    Expect(")");
                    ExpectEnd();
                    Add(dw, label);
                    stack.Push((dw, cur));
                    cur = dw.Body;
                    return null;
                }
                if (char.IsLetter(sc.Peek()) && sc.TopLevel('=', sc.P) > 0)
                {
                    var d = Mark(new DoLoop { Term = term, Name = pendingName });
                    d.Var = Ident();
                    Expect("=");
                    d.E1 = ParseExpr();
                    Expect(",");
                    d.E2 = ParseExpr();
                    if (AcceptOp(",")) d.E3 = ParseExpr();
                    ExpectEnd();
                    Add(d, label);
                    stack.Push((d, cur));
                    cur = d.Body;
                    return null;
                }
                sc.P = save;
            }

            if (sc.Accept("CALL"))
            {
                var c = Mark(new CallStmt { Name = Ident(), Args = new List<Expr>() });
                if (AcceptOp("("))
                {
                    if (!AcceptOp(")"))
                    {
                        do c.Args.Add(Argument()); while (AcceptOp(","));
                        Expect(")");
                    }
                }
                ExpectEnd();
                return c;
            }
            if (sc.StartsWith("GOTO") || sc.StartsWith("GO"))
            {
                int save = sc.P;
                if (!sc.Accept("GOTO")) { sc.P = save; }
                else
                {
                    if (char.IsDigit(sc.Peek()))
                    {
                        var g = Mark(new GotoStmt { Target = Label() });
                        ExpectEnd();
                        return g;
                    }
                    if (sc.Peek() == '(')
                    {
                        sc.P++;
                        var targets = new List<int>();
                        do targets.Add(Label()); while (AcceptOp(","));
                        Expect(")");
                        AcceptOp(",");
                        var cg = Mark(new ComputedGoto { Targets = targets, Index = ParseExpr() });
                        ExpectEnd();
                        return cg;
                    }
                    if (char.IsLetter(sc.Peek()))
                    {
                        var ag = Mark(new AssignedGoto { Var = Ident(), Targets = new List<int>() });
                        AcceptOp(",");
                        if (AcceptOp("("))
                        {
                            do ag.Targets.Add(Label()); while (AcceptOp(","));
                            Expect(")");
                        }
                        ExpectEnd();
                        return ag;
                    }
                    sc.P = save;
                }
            }
            if (sc.C.Substring(sc.P) == "CONTINUE") return Mark(new ContinueStmt());
            if (sc.Accept("RETURN"))
            {
                var r = Mark(new ReturnStmt());
                if (!sc.AtEnd) r.Alt = ParseExpr();
                ExpectEnd();
                return r;
            }
            if ((sc.StartsWith("ALLOCATE(") || sc.StartsWith("DEALLOCATE(")) && sc.C.EndsWith(")"))
            {
                bool dealloc = sc.StartsWith("DEALLOCATE");
                sc.P += dealloc ? 11 : 9;
                var al = Mark(new AllocStmt { Dealloc = dealloc });
                do
                {
                    if (sc.StartsWith("STAT=")) { sc.P += 5; al.Stat = ParseExpr(); continue; }
                    if (sc.StartsWith("ERRMSG=")) throw Err("ERRMSG= isn't supported");
                    if (sc.StartsWith("SOURCE=") || sc.StartsWith("MOLD=")) throw Err("SOURCE= and MOLD= aren't supported");
                    var item = new AllocItem { Ref = new NameRef { Name = Ident() } };
                    if (!dealloc)
                    {
                        Expect("(");
                        item.Dims = new List<Dim>();
                        do
                        {
                            var d = new Dim();
                            var a = ParseExpr();
                            if (AcceptOp(":")) { d.Lo = a; d.Hi = ParseExpr(); } else { d.Lo = One(); d.Hi = a; }
                            item.Dims.Add(d);
                        } while (AcceptOp(","));
                        Expect(")");
                    }
                    al.Items.Add(item);
                } while (AcceptOp(","));
                Expect(")");
                ExpectEnd();
                return al;
            }
            if (sc.StartsWith("STOP") || sc.StartsWith("PAUSE"))
            {
                bool pause = sc.StartsWith("PAUSE");
                int save = sc.P;
                sc.P += pause ? 5 : 4;
                string code = "";
                if (!sc.AtEnd)
                {
                    var t = sc.Next();
                    if (t.K == TK.Int) code = t.S;
                    else if (t.K == TK.Str) code = Encoding.Latin1.GetString(t.Bytes);
                    else { sc.P = save; goto notStop; }
                }
                if (!sc.AtEnd) { sc.P = save; goto notStop; }
                return Mark(new StopStmt { Code = code, Pause = pause });
            }
        notStop:
            if (sc.StartsWith("ASSIGN") && char.IsDigit(sc.Peek(6)))
            {
                sc.P += 6;
                int lab = Label();
                if (!sc.Accept("TO")) throw Err("expected TO in ASSIGN");
                var a = Mark(new AssignLabel { Target = lab, Var = Ident() });
                u.AssignedLabels.Add(lab);
                u.Get(a.Var).AssignTarget = true;
                ExpectEnd();
                return a;
            }
            if (sc.StartsWith("WRITE(")) { sc.P += 5; return Io(false); }
            if (sc.StartsWith("READ"))
            {
                int save = sc.P;
                sc.P += 4;
                if (sc.Peek() == '(') return Io(true);
                // READ f [, list]
                var io = Mark(new IoStmt { Read = true, Unit = null });
                FormatSpec(io, PositionalFormat());
                if (AcceptOp(",")) IoList(io);
                ExpectEnd();
                return io;
            }
            if (sc.StartsWith("PRINT"))
            {
                sc.P += 5;
                var io = Mark(new IoStmt { Read = false, Unit = new Const { T = Ty.Int, I = 6 } });
                FormatSpec(io, PositionalFormat());
                if (AcceptOp(",")) IoList(io);
                ExpectEnd();
                return io;
            }
            foreach (var k in new[] { "OPEN", "CLOSE", "INQUIRE", "REWIND", "BACKSPACE", "ENDFILE" })
            {
                if (sc.StartsWith(k)) return FileOp(k);
            }
            throw Err("can't understand this statement");
        }

        /// <summary>The text is NAME( ... ) followed by = : an assignment to an array called WHERE or FORALL.</summary>
        bool AssignAfterParen()
        {
            int open = sc.C.IndexOf('(', sc.P);
            int close = open < 0 ? -1 : sc.Match(open);
            if (close < 0) return false;
            return close + 1 < sc.C.Length && sc.C[close + 1] == '=' && !(close + 2 < sc.C.Length && sc.C[close + 2] == '=');
        }

        IfBlock TopIf(string what)
        {
            if (stack.Count == 0 || stack.Peek().frame is not IfBlock ib || ib.IsSelect) throw Err(what + " without IF ... THEN");
            return ib;
        }

        int Label()
        {
            int n = sc.Digits();
            if (n <= 0) throw Err("expected a statement label");
            return n;
        }

        Expr Argument()
        {
            if (sc.Peek() == '*' || sc.Peek() == '&')
            {
                sc.P++;
                return new NameRef { Name = "*", AltReturn = Label() };
            }
            return ParseExpr();
        }

        // ---------------- I/O ----------------

        Expr PositionalFormat()
        {
            if (sc.Peek() == '*') { sc.P++; return new Star(); }
            return ParseExpr();
        }

        void FormatSpec(IoStmt io, Expr f)
        {
            if (f is Star) io.Fmt = f;
            else if (f is Const c && c.T.IsInt) { io.FmtLabel = (int)c.I; io.Fmt = f; }
            else io.Fmt = f;
        }

        Stmt Io(bool read)
        {
            var io = Mark(new IoStmt { Read = read });
            Expect("(");
            int pos = 0;
            bool haveUnit = false;
            do
            {
                string key = null;
                if (char.IsLetter(sc.Peek()))
                {
                    int p0 = sc.P;
                    string id = Ident();
                    if (sc.Peek() == '=' && sc.Peek(1) != '=') { sc.P++; key = id; }
                    else sc.P = p0;
                }
                Expr v = sc.Peek() == '*' && (sc.Peek(1) == ',' || sc.Peek(1) == ')') ? StarTok() : ParseExpr();
                if (key == null)
                {
                    key = pos == 0 ? "UNIT" : pos == 1 ? "FMT" : throw Err("too many positional items in " + (read ? "READ" : "WRITE"));
                    pos++;
                }
                if (key == "UNIT") { io.Unit = v is Star ? null : v; haveUnit = true; }
                else if (key == "FMT") FormatSpec(io, v);
                else if (key == "NML") io.Fmt = v;
                else io.Spec[key] = v;
            } while (AcceptOp(","));
            Expect(")");
            if (!haveUnit) throw Err("no unit in " + (read ? "READ" : "WRITE"));
            if (!sc.AtEnd)
            {
                AcceptOp(",");
                IoList(io);
            }
            ExpectEnd();
            return io;
        }

        Expr StarTok() { sc.P++; return new Star(); }

        void IoList(IoStmt io)
        {
            do io.Items.Add(IoItem()); while (AcceptOp(","));
        }

        Expr IoItem()
        {
            if (sc.Peek() != '(') return ParseExpr();
            int p0 = sc.P;
            sc.P++;
            var items = new List<Expr> { IoItem() };
            while (AcceptOp(","))
            {
                if (char.IsLetter(sc.Peek()))
                {
                    int p1 = sc.P;
                    string v = Ident();
                    if (sc.Peek() == '=' && sc.Peek(1) != '=')
                    {
                        sc.P++;
                        var id = new ImpliedDo { Items = items, Var = v, E1 = ParseExpr() };
                        Expect(",");
                        id.E2 = ParseExpr();
                        if (AcceptOp(",")) id.E3 = ParseExpr();
                        Expect(")");
                        return id;
                    }
                    sc.P = p1;
                }
                items.Add(IoItem());
            }
            // just a parenthesized expression (or a complex constant)
            sc.P = p0;
            return ParseExpr();
        }

        Stmt FileOp(string kind)
        {
            sc.P += kind.Length;
            var f = Mark(new FileStmt { Kind = kind });
            if (sc.Peek() == '(' && (kind != "REWIND" && kind != "BACKSPACE" && kind != "ENDFILE" || LooksLikeSpecList()))
            {
                sc.P++;
                int pos = 0;
                do
                {
                    string key = null;
                    if (char.IsLetter(sc.Peek()))
                    {
                        int p0 = sc.P;
                        string id = Ident();
                        if (sc.Peek() == '=' && sc.Peek(1) != '=') { sc.P++; key = id; }
                        else sc.P = p0;
                    }
                    var v = ParseExpr();
                    if (key == null)
                    {
                        if (pos++ > 0) throw Err("only the unit can be given without a keyword");
                        key = "UNIT";
                    }
                    f.Spec[key] = v;
                } while (AcceptOp(","));
                Expect(")");
            }
            else f.Spec["UNIT"] = ParseExpr();
            ExpectEnd();
            if (!f.Spec.ContainsKey("UNIT") && !(kind == "INQUIRE" && f.Spec.ContainsKey("FILE"))) throw Err(kind + " without a unit");
            return f;
        }

        bool LooksLikeSpecList()
        {
            int close = sc.Match(sc.P);
            return close == sc.C.Length - 1;
        }

        /// <summary>FORMAT text from the raw statement: the parenthesized list with blanks removed
        /// outside character constants and Hollerith fields (case kept).</summary>
        string FormatText(string raw)
        {
            int i = 0, n = 0;
            while (i < raw.Length && n < 6) { if (raw[i] != ' ' && raw[i] != '\t') n++; i++; }
            while (i < raw.Length && raw[i] != '(') i++;
            var sb = new StringBuilder();
            char prev = '(';
            for (; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\'' || c == '"')
                {
                    sb.Append(c);
                    for (i++; i < raw.Length; i++)
                    {
                        sb.Append(raw[i]);
                        if (raw[i] == c)
                        {
                            if (i + 1 < raw.Length && raw[i + 1] == c) { sb.Append(c); i++; continue; }
                            break;
                        }
                    }
                    prev = c;
                    continue;
                }
                if (c == '!') break;
                if (c == ' ' || c == '\t') continue;
                if (char.IsDigit(c) && (prev == '(' || prev == ',' || prev == '/' || prev == ':' || prev == 'P' || prev == 'p'))
                {
                    int j = i, cnt = 0;
                    while (j < raw.Length && (char.IsDigit(raw[j]) || raw[j] == ' ')) { if (raw[j] != ' ') cnt = cnt * 10 + raw[j] - '0'; j++; }
                    if (j < raw.Length && (raw[j] == 'H' || raw[j] == 'h'))
                    {
                        sb.Append(cnt.ToString(CultureInfo.InvariantCulture)).Append('H');
                        j++;
                        for (int k = 0; k < cnt; k++, j++) sb.Append(j < raw.Length ? raw[j] : ' ');
                        i = j - 1;
                        prev = 'H';
                        continue;
                    }
                }
                sb.Append(c);
                prev = c;
            }
            string s = sb.ToString();
            int last = s.LastIndexOf(')');
            return last >= 0 ? s.Substring(0, last + 1) : s;
        }

        // ================================================================ expressions

        public Expr ParseExpr() => Eqv();

        Expr Eqv()
        {
            var a = Or();
            for (; ; )
            {
                if (AcceptDot("EQV")) a = new Binary { Op = "EQV", A = a, B = Or() };
                else if (AcceptDot("NEQV") || AcceptDot("XOR")) a = new Binary { Op = "NEQV", A = a, B = Or() };
                else return a;
            }
        }

        Expr Or()
        {
            var a = And();
            while (AcceptDot("OR")) a = new Binary { Op = "OR", A = a, B = And() };
            return a;
        }

        Expr And()
        {
            var a = Not();
            while (AcceptDot("AND")) a = new Binary { Op = "AND", A = a, B = Not() };
            return a;
        }

        Expr Not()
        {
            if (AcceptDot("NOT")) return new Unary { Op = "NOT", X = Not() };
            return Rel();
        }

        Expr Rel()
        {
            var a = Concat();
            var t = sc.PeekTok();
            string op = null;
            if (t.K == TK.DotOp && (t.S == "EQ" || t.S == "NE" || t.S == "LT" || t.S == "LE" || t.S == "GT" || t.S == "GE")) op = t.S;
            else if (t.K == TK.Op)
                op = t.S switch { "==" => "EQ", "/=" => "NE", "<" => "LT", "<=" => "LE", ">" => "GT", ">=" => "GE", _ => null };
            if (op == null) return a;
            sc.Next();
            return new Binary { Op = op, A = a, B = Concat() };
        }

        Expr Concat()
        {
            var a = Add();
            while (sc.Peek() == '/' && sc.Peek(1) == '/') { sc.P += 2; a = new Binary { Op = "//", A = a, B = Add() }; }
            return a;
        }

        Expr Add()
        {
            Expr a;
            if (sc.Peek() == '-') { sc.P++; a = new Unary { Op = "-", X = Mul() }; }
            else if (sc.Peek() == '+') { sc.P++; a = Mul(); }
            else a = Mul();
            for (; ; )
            {
                if (sc.Peek() == '+') { sc.P++; a = new Binary { Op = "+", A = a, B = Mul() }; }
                else if (sc.Peek() == '-') { sc.P++; a = new Binary { Op = "-", A = a, B = Mul() }; }
                else return a;
            }
        }

        Expr Mul()
        {
            var a = Pow();
            for (; ; )
            {
                if (sc.Peek() == '*' && sc.Peek(1) != '*') { sc.P++; a = new Binary { Op = "*", A = a, B = Pow() }; }
                else if (sc.Peek() == '/' && sc.Peek(1) != '/' && sc.Peek(1) != '=' && sc.Peek(1) != ')') { sc.P++; a = new Binary { Op = "/", A = a, B = Pow() }; }
                else return a;
            }
        }

        Expr Pow()
        {
            var a = Primary();
            if (sc.Peek() == '*' && sc.Peek(1) == '*')
            {
                sc.P += 2;
                Expr b;
                if (sc.Peek() == '-') { sc.P++; b = new Unary { Op = "-", X = Pow() }; }
                else if (sc.Peek() == '+') { sc.P++; b = Pow(); }
                else b = Pow();
                return new Binary { Op = "**", A = a, B = b };
            }
            return a;
        }

        Expr Primary()
        {
            // unary minus inside a term (a*-b), accepted like most compilers
            if (sc.Peek() == '-') { sc.P++; return new Unary { Op = "-", X = Pow() }; }
            if (sc.Peek() == '+') { sc.P++; return Pow(); }
            if (sc.Peek() == '[' || (sc.Peek() == '(' && sc.Peek(1) == '/' && sc.Peek(2) != ')'))
            {
                bool sq = sc.Peek() == '[';
                sc.P += sq ? 1 : 2;
                var ac = new ArrayCtor();
                do
                {
                    var it = ParseExpr();
                    ac.Items.Add(it);
                } while (AcceptOp(","));
                if (sq) Expect("]"); else { Expect("/"); Expect(")"); }
                return ac;
            }
            if (sc.Peek() == '(')
            {
                sc.P++;
                var e = ParseExpr();
                if (AcceptOp(","))

                {
                    var im = ParseExpr();
                    Expect(")");
                    return new Binary { Op = "CMPLX", A = e, B = im };
                }
                Expect(")");
                return new Unary { Op = "()", X = e };
            }
            var t = sc.Next();
            switch (t.K)
            {
                case TK.Int:
                    {
                        if (!long.TryParse(t.S, NumberStyles.None, CultureInfo.InvariantCulture, out long v)) throw Err("integer constant too big: " + t.S);
                        return new Const { T = v > int.MaxValue ? new Ty(BT.Int8) : Ty.Int, I = v, Text = t.S };
                    }
                case TK.Real:
                    {
                        string s = t.S.Replace('D', 'E').Replace('Q', 'E');
                        bool dbl = t.S.Contains('D') || t.S.Contains('Q');
                        double v = dbl ? double.Parse(s, CultureInfo.InvariantCulture) : float.Parse(s, CultureInfo.InvariantCulture);
                        return new Const { T = dbl ? Ty.Dbl : Ty.Real, D = v, Text = t.S };
                    }
                case TK.Logical:
                    return new Const { T = Ty.Log, L = t.S == "TRUE" };
                case TK.Str:
                    return new Const { T = Ty.Chr(t.Bytes.Length), S = t.Bytes, Hollerith = t.Hollerith };
                case TK.Ident:
                    return NameTail(t.S);
                default:
                    throw Err(t.K == TK.End ? "the statement ends where a value was expected (is something missing, or past column 72?)"
                                            : "unexpected '" + t + "' in an expression");
            }
        }

        Expr NameTail(string name)
        {
            var first = NameTail0(name);
            if (sc.Peek() != '%') return first;
            var last = (NameRef)first;
            while (sc.Peek() == '%')
            {
                sc.P++;
                string comp = Ident();
                var n = (NameRef)NameTail0(comp);
                last.Next = n;
                last = n;
            }
            return first;
        }

        /// <summary>TYPE name, TYPE :: name or TYPE, attributes :: name: the start of a derived type definition.</summary>
        bool TryTypeDef()
        {
            if (!sc.StartsWith("TYPE") || sc.StartsWith("TYPE(") || sc.TopLevel('=', 0) >= 0) return false;
            char c = sc.Peek(4);
            if (!(char.IsLetter(c) || c == ',' || c == ':')) return false;
            int save = sc.P;
            sc.P += 4;
            while (AcceptOp(","))
            {
                string at = Ident();
                if (at == "EXTENDS" || at == "ABSTRACT" || at == "BIND") throw Err("type extension isn't supported");
            }
            if (sc.StartsWith("::")) sc.P += 2;
            string name = Ident();
            ExpectEnd();
            if (Types.ContainsKey(name)) throw Err("the type " + name + " is already defined");
            typeCur = new TypeDef { Name = name, File = rs.File, Line = rs.Line, Home = u };
            Types[name] = typeCur;
            typeOuter = u;
            u = new Unit { Kind = "TYPE", Name = "TYPE " + name, File = rs.File, Line = rs.Line };
            return true;
        }

        /// <summary>After "lo:" (lo may be missing): hi, and an optional ":step".</summary>
        Range RangeRest(Expr lo)
        {
            var g = new Range { Lo = lo };
            if (sc.Peek() != ')' && sc.Peek() != ',' && sc.Peek() != ':') g.Hi = ParseExpr();
            if (sc.Peek() == ':') { sc.P++; g.Step = ParseExpr(); }
            return g;
        }

        static readonly Dictionary<string, string[]> KeywordParams = new()
        {
            ["SUM"] = new[] { "ARRAY", "DIM", "MASK" }, ["PRODUCT"] = new[] { "ARRAY", "DIM", "MASK" },
            ["MAXVAL"] = new[] { "ARRAY", "DIM", "MASK" }, ["MINVAL"] = new[] { "ARRAY", "DIM", "MASK" },
            ["MAXLOC"] = new[] { "ARRAY", "DIM", "MASK" }, ["MINLOC"] = new[] { "ARRAY", "DIM", "MASK" },
            ["COUNT"] = new[] { "MASK", "DIM" }, ["ANY"] = new[] { "MASK", "DIM" }, ["ALL"] = new[] { "MASK", "DIM" },
            ["SIZE"] = new[] { "ARRAY", "DIM" }, ["LBOUND"] = new[] { "ARRAY", "DIM" }, ["UBOUND"] = new[] { "ARRAY", "DIM" },
            ["SHAPE"] = new[] { "SOURCE" },
            ["CSHIFT"] = new[] { "ARRAY", "SHIFT", "DIM" }, ["EOSHIFT"] = new[] { "ARRAY", "SHIFT", "BOUNDARY", "DIM" },
            ["RESHAPE"] = new[] { "SOURCE", "SHAPE", "PAD", "ORDER" }, ["SPREAD"] = new[] { "SOURCE", "DIM", "NCOPIES" },
            ["PACK"] = new[] { "ARRAY", "MASK", "VECTOR" }, ["UNPACK"] = new[] { "VECTOR", "MASK", "FIELD" },
            ["MERGE"] = new[] { "TSOURCE", "FSOURCE", "MASK" },
            ["MATMUL"] = new[] { "MATRIX_A", "MATRIX_B" }, ["TRANSPOSE"] = new[] { "MATRIX" }, ["DOT_PRODUCT"] = new[] { "VECTOR_A", "VECTOR_B" },
        };

        /// <summary>If a NAME= comes next in an argument list and NAME is the name of an argument of an array function: that name (and past the =).</summary>
        string KeywordAt()
        {
            int p = sc.P;
            while (p < sc.C.Length && (char.IsLetterOrDigit(sc.C[p]) || sc.C[p] == '_')) p++;
            if (p == sc.P || p >= sc.C.Length || sc.C[p] != '=' || (p + 1 < sc.C.Length && sc.C[p + 1] == '=')) return null;
            string n = sc.C.Substring(sc.P, p - sc.P);
            if (!char.IsLetter(n[0]) || !KeywordParams.Values.Any(v => Array.IndexOf(v, n) >= 0)) return null;
            sc.P = p + 1;
            return n;
        }

        /// <summary>Put the arguments of an array function in the order of its parameters, leaving DefaultArg where one was skipped.</summary>
        List<Expr> OrderKeywords(string fn, List<Expr> args)
        {
            if (!KeywordParams.TryGetValue(fn, out var ps)) throw Err("keyword arguments (NAME=value) aren't supported for " + fn);
            var r = new List<Expr>();
            bool seenKw = false;
            foreach (var a in args)
            {
                if (a is KwArg k)
                {
                    seenKw = true;
                    int i = Array.IndexOf(ps, k.Name);
                    if (i < 0) throw Err(fn + " has no argument called " + k.Name);
                    while (r.Count <= i) r.Add(null);
                    if (r[i] != null) throw Err("the argument " + k.Name + " of " + fn + " is given twice");
                    r[i] = k.Value;
                }
                else
                {
                    if (seenKw) throw Err("in a call of " + fn + ", an argument without a name can't follow one with a name");
                    r.Add(a);
                }
            }
            for (int i = 0; i < r.Count; i++) r[i] ??= new DefaultArg();
            return r;
        }

        Expr NameTail0(string name)
        {
            var r = new NameRef { Name = name };
            if (sc.Peek() != '(') return r;
            sc.P++;
            var args = new List<Expr>();
            if (sc.Peek() == ')') { sc.P++; r.Args = args; return r; }
            // items are expressions or ranges lo:hi:step
            for (; ; )
            {
                string kw = KeywordAt();
                if (kw != null) args.Add(new KwArg { Name = kw, Value = ParseExpr() });
                else if (sc.Peek() == ':') { sc.P++; args.Add(RangeRest(null)); }
                else
                {
                    var a = Argument();
                    if (sc.Peek() == ':') { sc.P++; args.Add(RangeRest(a)); }
                    else args.Add(a);
                }
                if (!AcceptOp(",")) break;
            }
            Expect(")");
            if (args.Any(a => a is KwArg)) args = OrderKeywords(name, args);
            if (args.Count == 1 && args[0] is Range sr && sr.Step == null)
            {
                // A(lo:hi) is a substring of a CHARACTER variable, or a section of an array (the emitter knows which)
                r.HasSub = true; r.Lo = sr.Lo; r.Hi = sr.Hi;
                return r;
            }
            r.Args = args;
            if (sc.Peek() == '(')
            {
                // substring of an array element / function result
                int close = sc.Match(sc.P);
                int colonAt = sc.TopLevel(':', sc.P + 1);
                if (colonAt > sc.P && colonAt < close)
                {
                    sc.P++;
                    if (sc.Peek() != ':') r.Lo = ParseExpr();
                    Expect(":");
                    if (sc.Peek() != ')') r.Hi = ParseExpr();
                    Expect(")");
                    r.HasSub = true;
                }
            }
            return r;
        }

        // ================================================================ helpers

        string Ident()
        {
            var t = sc.Next();
            if (t.K != TK.Ident) throw Err("expected a name, found '" + t + "'");
            return t.S;
        }

        bool AcceptOp(string op)
        {
            if (op == "/" && sc.StartsWith("//")) return false;
            if (op == "*" && sc.StartsWith("**")) return false;
            if (op == "=" && sc.StartsWith("==")) return false;
            return sc.Accept(op);
        }

        bool AcceptDot(string name)
        {
            var t = sc.PeekTok();
            if (t.K == TK.DotOp && t.S == name) { sc.Next(); return true; }
            if (name == "AND" && t.K == TK.Op && t.S == "&") { sc.Next(); return true; }
            return false;
        }

        void Expect(string op)
        {
            if (!sc.Accept(op))
                throw Err("expected '" + op + "'" + (sc.AtEnd ? " at the end of the statement" : " before '" + Shorten(sc.Rest) + "'"));
        }

        static string Shorten(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length && sb.Length < 20; i++)
            {
                if (s[i] == '\u0001') { sb.Append("'...'"); i++; continue; }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        void ExpectEnd()
        {
            if (!sc.AtEnd) throw Err("unexpected '" + Shorten(sc.Rest) + "'");
        }
    }
}
