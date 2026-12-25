using System.Collections.Generic;

namespace SpFortran.Compiler
{
    /// <summary>Fortran data types. Int1..Int8 are INTEGER*1..*8, Log1..Log4 LOGICAL*1..*4.</summary>
    public enum BT { None, Int1, Int2, Int4, Int8, Real4, Real8, Cplx8, Cplx16, Log1, Log2, Log4, Char, Deriv }

    public struct Ty
    {
        public BT B;
        /// <summary>CHARACTER length: &gt;0 known, -1 for (*) (from the actual argument), 0 unknown yet.</summary>
        public int Len;
        public Expr LenExpr;   // CHARACTER*(expr) before it is evaluated
        public string TypeName; // derived type: its name
        public Ty(BT b, int len = 0) { B = b; Len = len; LenExpr = null; TypeName = null; }
        public bool IsDeriv => B == BT.Deriv;
        public static Ty Derived(string name) => new(BT.Deriv) { TypeName = name };
        public bool IsInt => B == BT.Int1 || B == BT.Int2 || B == BT.Int4 || B == BT.Int8;
        public bool IsReal => B == BT.Real4 || B == BT.Real8;
        public bool IsCplx => B == BT.Cplx8 || B == BT.Cplx16;
        public bool IsNum => IsInt || IsReal || IsCplx;
        public bool IsLog => B == BT.Log1 || B == BT.Log2 || B == BT.Log4;
        public bool IsChar => B == BT.Char;
        public override string ToString() => B == BT.Char ? "CHARACTER*" + Len : B == BT.Deriv ? "TYPE(" + TypeName + ")" : B.ToString();
        public static readonly Ty Int = new(BT.Int4), Real = new(BT.Real4), Dbl = new(BT.Real8),
            Log = new(BT.Log4), Cplx = new(BT.Cplx8), DCplx = new(BT.Cplx16), None = new(BT.None);
        public static Ty Chr(int n) => new(BT.Char, n);
    }

    // ------------------------------------------------------------------ expressions

    public abstract class Expr
    {
        public Ty T;
    }

    /// <summary>Integer, real, double, logical, character or complex constant.</summary>
    public sealed class Const : Expr
    {
        public long I;
        public double D;          // real / double / complex real part
        public double Im;         // complex imaginary part
        public bool L;
        public byte[] S;
        public bool Hollerith;
        public string Text;       // the literal as written (real constants)
    }

    /// <summary>NAME, NAME(args), NAME(args)(lo:hi) or NAME(lo:hi) before names are resolved.</summary>
    public sealed class NameRef : Expr
    {
        public string Name;
        public List<Expr> Args;   // null: no parentheses
        public bool HasSub;       // substring present
        public Expr Lo, Hi;       // substring bounds (either may be null)
        public int AltReturn = -1; // *label actual argument (CALL S(*10))
        public NameRef Next;      // component selection: P%X(1)%Y is P, then X(1), then Y
    }

    /// <summary>A derived type: TYPE name ... END TYPE.</summary>
    public sealed class TypeDef
    {
        public string Name, File; public int Line;
        public Unit Home;                       // the unit it was written in (for constants in the declarations)
        public List<Sym> Comps = new();         // in order; T, Dims
        public List<DataStmt> Defaults = new(); // default initial values
        public bool Ready; public int Size;
        public Dictionary<string, int> Offset = new();
        public Dictionary<string, Const> Init = new();
    }

    /// <summary>A subscript range lo:hi:step in A(2:4), A(:,1) or A(::2); any part may be missing.</summary>
    public sealed class Range : Expr { public Expr Lo, Hi, Step; }

    /// <summary>C# code standing for an expression (used when the compiler builds subscripts itself).</summary>
    public sealed class RawExpr : Expr { public string Code; public bool Ref; }

    /// <summary>[a, b, c] or (/ a, b, c /).</summary>
    public sealed class ArrayCtor : Expr { public List<Expr> Items = new(); }

    /// <summary>An argument written NAME=value (only for the array functions; the parser puts them in order and this is gone).</summary>
    public sealed class KwArg : Expr { public string Name; public Expr Value; }

    /// <summary>An argument that was left out, between two that were given (the parser fills the gap when keywords skip an argument).</summary>
    public sealed class DefaultArg : Expr { }

    public sealed class Unary : Expr
    {
        public string Op;   // "-", "+", "NOT"
        public Expr X;
    }

    public sealed class Binary : Expr
    {
        public string Op;   // + - * / ** // EQ NE LT LE GT GE AND OR EQV NEQV
        public Expr A, B;
    }

    /// <summary>Implied DO in an I/O list or DATA: (items, V = e1, e2 [, e3]).</summary>
    public sealed class ImpliedDo : Expr
    {
        public List<Expr> Items;
        public string Var;
        public Expr E1, E2, E3;
    }

    /// <summary>A bare * in an argument list or unit/format position.</summary>
    public sealed class Star : Expr { }

    // ------------------------------------------------------------------ statements

    public abstract class Stmt
    {
        public string File;
        public int Line;
        public int Label = -1;
    }

    public sealed class AssignStmt : Stmt { public Expr Lhs, Rhs; }
    public sealed class CallStmt : Stmt { public string Name; public List<Expr> Args; }
    public sealed class GotoStmt : Stmt { public int Target; }
    public sealed class ComputedGoto : Stmt { public List<int> Targets; public Expr Index; }
    public sealed class AssignedGoto : Stmt { public string Var; public List<int> Targets; }
    public sealed class ArithIf : Stmt { public Expr X; public int Neg, Zero, Pos; }
    public sealed class LogicalIf : Stmt { public Expr Cond; public Stmt Then; }
    public sealed class IfBlock : Stmt
    {
        public List<(Expr cond, List<Stmt> body, string file, int line)> Arms = new();
        public List<Stmt> Else;
        public int ElseLine; public string ElseFile;
        public int EndLine;
        /// <summary>SELECT CASE is built as an IF block whose conditions compare SelExpr.</summary>
        public bool IsSelect; public Expr SelExpr;
    }
    /// <summary>WHERE (mask) ... ELSEWHERE (mask) ... ELSEWHERE ... END WHERE; the one-line WHERE (mask) a = b has one arm.</summary>
    public sealed class WhereBlock : Stmt
    {
        public List<(Expr mask, List<Stmt> body)> Arms = new();
        public List<Stmt> Else;
        public int EndLine;
    }
    /// <summary>FORALL (i = lo:hi[:step], ..., mask) ... END FORALL; the one-line FORALL has one statement.</summary>
    public sealed class ForallBlock : Stmt
    {
        public List<(string name, Expr lo, Expr hi, Expr step)> Idx = new();
        public Expr Mask;
        public List<Stmt> Body = new();
        public int EndLine;
    }
    public sealed class DoLoop : Stmt
    {
        public string Var;
        public Expr E1, E2, E3;
        public int Term = -1;        // terminal statement label, -1 for END DO
        public List<Stmt> Body = new();
        public int EndLine;
        public string Name;          // construct name: name: DO ...
    }
    public sealed class DoWhile : Stmt
    {
        public Expr Cond;
        public int Term = -1;
        public List<Stmt> Body = new();
        public int EndLine;
        public string Name;
    }
    /// <summary>EXIT or CYCLE, of the innermost DO or of a named one.</summary>
    public sealed class ExitStmt : Stmt { public bool Cycle; public string Name; }
    public sealed class ContinueStmt : Stmt { }
    public sealed class ReturnStmt : Stmt { public Expr Alt; }
    public sealed class AllocItem { public NameRef Ref; public List<Dim> Dims; }
    public sealed class AllocStmt : Stmt { public bool Dealloc; public List<AllocItem> Items = new(); public Expr Stat; }
    public sealed class StopStmt : Stmt { public string Code; public bool Pause; }
    public sealed class AssignLabel : Stmt { public int Target; public string Var; }
    public sealed class EndStmt : Stmt { }
    /// <summary>ENTRY name (args): another way into the subprogram.</summary>
    public sealed class EntryStmt : Stmt { public string Name; public List<string> Args = new(); public int No; }

    /// <summary>READ / WRITE / PRINT.</summary>
    public sealed class IoStmt : Stmt
    {
        public bool Read;
        public Expr Unit;            // null: * (or PRINT / READ fmt,)
        public Expr Fmt;             // null: unformatted; Star: list-directed; Const int: label; else char expr
        public int FmtLabel = -1;
        public Dictionary<string, Expr> Spec = new();   // IOSTAT, ERR, END, REC ...
        public List<Expr> Items = new();
    }

    /// <summary>OPEN, CLOSE, REWIND, BACKSPACE, ENDFILE, INQUIRE.</summary>
    public sealed class FileStmt : Stmt
    {
        public string Kind;
        public Dictionary<string, Expr> Spec = new();
    }

    // ------------------------------------------------------------------ program units

    public sealed class Dim { public Expr Lo, Hi; /* Hi null: assumed size (*) */ public bool Deferred; /* (:) of an allocatable array */ }

    public sealed class Sym
    {
        public string Name;
        public Ty T;
        public bool Typed;                 // explicitly declared type
        public List<Dim> Dims;             // null: scalar
        public bool IsParam; public Expr ParamExpr; public Const ParamVal;
        public bool External, Intrinsic, Save, InData;
        public string Common;              // COMMON block name ("" blank common)
        public string ModOrig;             // for a module variable: its name in the module's block
        public int Offset = -1;            // byte offset in COMMON block or EQUIVALENCE group
        public int Equiv = -1;             // EQUIVALENCE group number
        public int DummyIndex = -1;
        public bool IsProcDummy;           // dummy used as a procedure
        public bool NeedsBox;              // a scalar passed to an array dummy: lives in a 1-element array
        public bool NeedsRaw;              // an array passed as another type: byte-backed
        public bool Alloc;                 // ALLOCATABLE array: an FAlloc object, bounds known at run time
        public StmtFunc StmtFunc;
        public bool AssignTarget;          // ASSIGN n TO this
        public bool Used;
        public string DeclFile; public int DeclLine;

        public bool IsArray => Dims != null;
        public bool IsDummy => DummyIndex >= 0;
    }

    public sealed class StmtFunc { public List<string> Args; public Expr Body; public string File; public int Line; }

    public sealed class DataStmt
    {
        public string File; public int Line;
        public List<Expr> Targets = new();
        public List<(Expr rep, Expr value)> Values = new();   // rep null: once
    }

    public sealed class UseSpec
    {
        public string Module; public bool Only; public string File; public int Line;
        public List<(string local, string orig)> Items = new();   // renames, or the ONLY list
    }

    public sealed class Unit
    {
        public string Kind;                // PROGRAM SUBROUTINE FUNCTION BLOCKDATA
        public string Name;
        public List<string> Args = new();  // "*" for an alternate-return dummy
        public Ty FuncType; public bool FuncTyped;
        public string File; public int Line; public int EndLine;
        public Dictionary<string, Sym> Syms = new();
        public List<string> SymOrder = new();
        public Ty[] Implicit = new Ty[26];
        /// <summary>ENTRY statements of this subprogram, in order (numbered from 1).</summary>
        public List<EntryStmt> Entries = new();
        /// <summary>For the pseudo-unit of an ENTRY: the subprogram it belongs to.</summary>
        public Unit Parent;
        public int EntryNo;
        public bool ImplicitNone;
        public List<Stmt> Body = new();
        public List<(string block, List<string> names)> Commons = new();
        public List<List<NameRef>> Equivs = new();
        public List<DataStmt> Data = new();
        public Dictionary<int, string> Formats = new();
        public HashSet<int> AssignedLabels = new();
        public bool SaveAll;
        /// <summary>RESULT(name) of a FUNCTION; null when the result variable is the function's own name.</summary>
        public string Res;
        /// <summary>A MODULE is kept as a BLOCKDATA-like unit: its variables are one COMMON block, its constants are PARAMETERs.</summary>
        public bool IsModule;
        /// <summary>For an internal procedure (after CONTAINS): the unit that contains it.</summary>
        public Unit Host;
        /// <summary>Host variables the procedure uses, passed to it as extra arguments, and host constants it copies.</summary>
        public List<string> HostVars = new(), HostParams = new();
        public string ModBlock;
        public List<UseSpec> Uses = new();
        public bool Recursive;
        public string ResultName => Res ?? Name;
        public List<string> Externals = new();
        public Dictionary<string, List<string>> Namelists = new();

        public Unit()
        {
            for (int i = 0; i < 26; i++) Implicit[i] = i >= 'I' - 'A' && i <= 'N' - 'A' ? Ty.Int : Ty.Real;
        }

        public Sym Get(string name)
        {
            if (Syms.TryGetValue(name, out var s)) return s;
            s = new Sym { Name = name, T = ImplicitType(name) };
            Syms[name] = s;
            SymOrder.Add(name);
            return s;
        }

        public bool Has(string name) => Syms.ContainsKey(name);

        public Ty ImplicitType(string name)
        {
            char c = name[0];
            if (c < 'A' || c > 'Z') return Ty.Real;
            return Implicit[c - 'A'];
        }
    }
}
