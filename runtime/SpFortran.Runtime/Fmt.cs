using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SpFortran.Runtime
{
    // The FORMAT engine. A port of libf2c's fmt.c (parse + interpreter), wrtfmt.c / wref.c (output
    // edit descriptors) and rdfmt.c (input edit descriptors). libf2c is Copyright 1990-1997 AT&T,
    // Lucent Technologies and Bellcore; see THIRD-PARTY-NOTICES.md. The structure, the op codes and
    // the variable names follow the C so the two can be compared line by line.

    /// <summary>Kinds of I/O list item (libf2c works from the item's byte length; we keep the type).</summary>
    public enum VK : byte { I1, I2, I4, I8, R4, R8, L1, L2, L4, Ch }

    /// <summary>One I/O list item on its way to or from the format engine.</summary>
    public struct Val
    {
        public VK K;
        public long I;
        public double D;
        public FStr S;

        public int Len => K switch
        {
            VK.I1 or VK.L1 => 1,
            VK.I2 or VK.L2 => 2,
            VK.I4 or VK.L4 or VK.R4 => 4,
            VK.I8 or VK.R8 => 8,
            _ => S.Len,
        };
        public bool IsReal => K == VK.R4 || K == VK.R8;

        /// <summary>The item's bytes as they'd sit in memory (little-endian), for A and Z edits.</summary>
        public byte[] Bytes()
        {
            switch (K)
            {
                case VK.Ch: return S.RO.ToArray();
                case VK.R4: return BitConverter.GetBytes((float)D);
                case VK.R8: return BitConverter.GetBytes(D);
                default:
                    var b = BitConverter.GetBytes(I);
                    Array.Resize(ref b, Len);
                    return b;
            }
        }

        public void SetBytes(byte[] b)
        {
            switch (K)
            {
                case VK.Ch: b.AsSpan(0, S.Len).CopyTo(S.Span); break;
                case VK.R4: D = BitConverter.ToSingle(b, 0); break;
                case VK.R8: D = BitConverter.ToDouble(b, 0); break;
                default:
                    var w = new byte[8];
                    Array.Copy(b, w, Len);
                    I = BitConverter.ToInt64(w, 0);
                    if (Len == 1) I = (sbyte)I; else if (Len == 2) I = (short)I; else if (Len == 4) I = (int)I;
                    break;
            }
        }

        /// <summary>Value for an integer edit (I, O, L): what libf2c gets by reading the item's
        /// memory as an integer of the item's size.</summary>
        public long AsInt()
        {
            switch (K)
            {
                case VK.R4: return BitConverter.SingleToInt32Bits((float)D);
                case VK.R8: return BitConverter.DoubleToInt64Bits(D);
                case VK.Ch:
                    {
                        var b = new byte[8];
                        int n = Math.Min(8, S.Len);
                        for (int i = 0; i < n; i++) b[i] = S[i];
                        long x = BitConverter.ToInt64(b, 0);
                        return n >= 4 ? (int)x : n == 2 ? (short)x : (sbyte)x;
                    }
                default: return I;
            }
        }

        /// <summary>Value for a real edit (F, E, G, D).</summary>
        public double AsReal()
        {
            switch (K)
            {
                case VK.R4: case VK.R8: return D;
                case VK.I4: case VK.L4: return BitConverter.Int32BitsToSingle((int)I);
                case VK.I8: return BitConverter.Int64BitsToDouble(I);
                default: return 0;
            }
        }
        public bool RealIsSingle => K != VK.R8 && K != VK.I8;
    }

    internal struct Syl
    {
        public int Op, P1, P2a, P2b;
        public int S;      // APOS / H: index of the quote / of the first character in the format
    }

    internal static partial class Fio
    {
        // op codes (fmt.h)
        const int RET1 = 1, REVERT = 2, GOTO = 3, X = 4, SLASH = 5, STACK = 6, I = 7, ED = 8, NED = 9, IM = 10,
            APOS = 11, H = 12, TL = 13, TR = 14, T = 15, COLON = 16, S = 17, SP = 18, SS = 19, P = 20, BN = 21,
            BZ = 22, F = 23, E = 24, EE = 25, D = 26, G = 27, GE = 28, L = 29, A = 30, AW = 31, O = 32, NONL = 33,
            OM = 34, Z = 35, ZM = 36;
        const int FMAX = 40, EXPMAX = 99999999, MAXFRACDIGS = 344;

        // ---- parser state (fmt.c) ----
        static string fmtbuf;
        static Syl[] syl = new Syl[300];
        static int parenlvl, pc, revloc;

        static readonly Dictionary<string, (Syl[] syl, int n)> parsed = new();

        static int OpGen(int a, int b, int c, int d)
        {
            if (pc >= syl.Length) throw new IoErr(100, "format too complicated");
            syl[pc].Op = a; syl[pc].P1 = b; syl[pc].P2a = c; syl[pc].P2b = d; syl[pc].S = 0;
            return pc++;
        }

        static char Ch(string s, int i) => i < s.Length ? s[i] : '\0';

        static int Skip(string s, int i) { while (Ch(s, i) == ' ') i++; return i; }

        static int ApEnd(string s, int i)
        {
            char quote = s[i++];
            for (; i < s.Length; i++)
            {
                if (s[i] != quote) continue;
                if (Ch(s, ++i) != quote) return i;
            }
            throw new IoErr(100, "bad string");
        }

        /// <summary>Returns -1 for "no number" when n1 == 0 (libf2c returns NULL).</summary>
        static int GtNum(string s, int i, out int n, int n1)
        {
            int m = 0, cnt = 0;
            for (char c = Ch(s, i); ; c = Ch(s, i))
            {
                if (c == ' ') { i++; continue; }
                if (c > '9' || c < '0') break;
                m = 10 * m + c - '0';
                cnt++;
                i++;
            }
            if (cnt == 0) { if (n1 == 0) i = -1; n = n1; }
            else n = m;
            return i;
        }

        static int FS(string s, int i, int curloc)
        {
            i = Skip(s, i);
            if (Ch(s, i++) != '(') return -1;
            if (parenlvl++ == 1) revloc = curloc;
            OpGen(RET1, curloc, 0, 0);
            if ((i = FList(s, i)) < 0) return -1;
            return Skip(s, i);
        }

        /// <summary>Non-editing descriptors. Returns 1 and sets p, or 0 if it isn't one.</summary>
        static int NeD(string s, int i, out int p)
        {
            int n, x, sign = 0;
            p = 0;
            switch (Ch(s, i))
            {
                default: return 0;
                case ':': OpGen(COLON, 0, 0, 0); break;
                case '$': OpGen(NONL, 0, 0, 0); break;
                case 'B': case 'b':
                    if (Ch(s, ++i) == 'z' || Ch(s, i) == 'Z') OpGen(BZ, 0, 0, 0);
                    else OpGen(BN, 0, 0, 0);
                    break;
                case 'S': case 's':
                    if (Ch(s, i + 1) == 's' || Ch(s, i + 1) == 'S') { x = SS; i++; }
                    else if (Ch(s, i + 1) == 'p' || Ch(s, i + 1) == 'P') { x = SP; i++; }
                    else x = S;
                    OpGen(x, 0, 0, 0);
                    break;
                case '/': OpGen(SLASH, 0, 0, 0); break;
                case '-': case '+':
                case '0': case '1': case '2': case '3': case '4':
                case '5': case '6': case '7': case '8': case '9':
                    if (Ch(s, i) == '-') { sign = 1; i++; }
                    else if (Ch(s, i) == '+') i++;
                    if ((i = GtNum(s, i, out n, 0)) < 0) { p = -1; return 1; }
                    switch (Ch(s, i))
                    {
                        default: return 0;
                        case 'P': case 'p': if (sign != 0) n = -n; OpGen(P, n, 0, 0); break;
                        case 'X': case 'x': OpGen(X, n, 0, 0); break;
                        case 'H': case 'h':
                            syl[OpGen(H, n, 0, 0)].S = i + 1;
                            if (i + 1 + n > s.Length) throw new IoErr(100, "hollerith runs past the end of the format");
                            i += n;
                            break;
                    }
                    break;
                case '"': case '\'':
                    syl[OpGen(APOS, 0, 0, 0)].S = i;
                    p = ApEnd(s, i);
                    return 1;
                case 'T': case 't':
                    if (Ch(s, i + 1) == 'l' || Ch(s, i + 1) == 'L') { x = TL; i++; }
                    else if (Ch(s, i + 1) == 'r' || Ch(s, i + 1) == 'R') { x = TR; i++; }
                    else x = T;
                    if ((i = GtNum(s, i + 1, out n, 0)) < 0) { p = -1; return 1; }
                    i--;
                    OpGen(x, n, 0, 0);
                    break;
                case 'X': case 'x': OpGen(X, 1, 0, 0); break;
                case 'P': case 'p': OpGen(P, 1, 0, 0); break;
            }
            p = i + 1;
            return 1;
        }

        /// <summary>Editing descriptors (with an optional repeat count).</summary>
        static int ED_(string s, int i, out int p)
        {
            int op = 0, im = 0, n, w, d, e, found = 0, x = 0;
            int sv = i;
            p = 0;
            i = GtNum(s, i, out n, 1);
            OpGen(STACK, n, 0, 0);
            char c = Ch(s, i++);
            switch (c)
            {
                default: break;
                case 'E': case 'e':
                case 'G': case 'g':
                    if (c == 'E' || c == 'e') x = 1;
                    found = 1;
                    if ((i = GtNum(s, i, out w, 0)) < 0) { p = -1; return 1; }
                    if (w == 0) break;
                    if (Ch(s, i) == '.') { if ((i = GtNum(s, i + 1, out d, 0)) < 0) { p = -1; return 1; } }
                    else d = 0;
                    if (Ch(s, i) != 'E' && Ch(s, i) != 'e')
                        OpGen(x == 1 ? E : G, w, d, 0);
                    else
                    {
                        if ((i = GtNum(s, i + 1, out e, 0)) < 0) { p = -1; return 1; }
                        OpGen(x == 1 ? EE : GE, w, d, e);
                    }
                    break;
                case 'O': case 'o': op = O; im = OM; goto finishI;
                case 'Z': case 'z': op = Z; im = ZM; goto finishI;
                case 'L': case 'l':
                    found = 1;
                    if ((i = GtNum(s, i, out w, 0)) < 0) { p = -1; return 1; }
                    if (w == 0) break;
                    OpGen(L, w, 0, 0);
                    break;
                case 'A': case 'a':
                    found = 1;
                    i = Skip(s, i);
                    if (Ch(s, i) >= '0' && Ch(s, i) <= '9')
                    {
                        i = GtNum(s, i, out w, 1);
                        if (w == 0) break;
                        OpGen(AW, w, 0, 0);
                        break;
                    }
                    OpGen(A, 0, 0, 0);
                    break;
                case 'F': case 'f':
                    if ((i = GtNum(s, i, out w, 0)) < 0) { p = -1; return 1; }
                    found = 1;
                    if (w == 0) break;
                    if (Ch(s, i) == '.') { if ((i = GtNum(s, i + 1, out d, 0)) < 0) { p = -1; return 1; } }
                    else d = 0;
                    OpGen(F, w, d, 0);
                    break;
                case 'D': case 'd':
                    found = 1;
                    if ((i = GtNum(s, i, out w, 0)) < 0) { p = -1; return 1; }
                    if (w == 0) break;
                    if (Ch(s, i) == '.') { if ((i = GtNum(s, i + 1, out d, 0)) < 0) { p = -1; return 1; } }
                    else d = 0;
                    OpGen(D, w, d, 0);
                    break;
                case 'I': case 'i':
                    op = I; im = IM;
                finishI:
                    if ((i = GtNum(s, i, out w, 0)) < 0) { p = -1; return 1; }
                    found = 1;
                    if (w == 0) break;
                    if (Ch(s, i) != '.') { OpGen(op, w, 0, 0); break; }
                    if ((i = GtNum(s, i + 1, out d, 0)) < 0) { p = -1; return 1; }
                    OpGen(im, w, d, 0);
                    break;
            }
            if (found == 0)
            {
                pc--; // unSTACK
                p = sv;
                return 0;
            }
            p = i;
            return 1;
        }

        static int ITem(string s, int i)
        {
            if (Ch(s, i) == ')') return i;
            if (NeD(s, i, out int t) != 0) return t;
            if (ED_(s, i, out t) != 0) return t;
            i = GtNum(s, i, out int n, 1);
            int curloc = OpGen(STACK, n, 0, 0);
            return FS(s, i, curloc);
        }

        static int FList(string s, int i)
        {
            while (i >= 0 && i < s.Length)
            {
                i = Skip(s, i);
                if ((i = ITem(s, i)) < 0) return -1;
                i = Skip(s, i);
                if (Ch(s, i) == ',') i++;
                else if (Ch(s, i) == ')')
                {
                    if (--parenlvl == 0)
                    {
                        OpGen(REVERT, revloc, 0, 0);
                        return ++i;
                    }
                    OpGen(GOTO, 0, 0, 0);
                    return ++i;
                }
            }
            return -1;
        }

        /// <summary>pars_f: parse a format (cached by its text).</summary>
        static void ParsF(string s)
        {
            fmtbuf = s;
            if (parsed.TryGetValue(s, out var c))
            {
                if (syl.Length < c.syl.Length) syl = new Syl[c.syl.Length];
                Array.Copy(c.syl, syl, c.n);
                return;
            }
            parenlvl = revloc = pc = 0;
            if (FS(s, 0, 0) < 0) throw new IoErr(100, "startio");
            var copy = new Syl[pc];
            Array.Copy(syl, copy, pc);
            if (parsed.Count < 1000) parsed[s] = (copy, pc);
        }

        // ---- interpreter state ----
        static readonly int[] cnt = new int[10], ret = new int[10];
        static int cp, rp;
        static bool workdone, nonl;
        static int cursor, recpos, hiwater, scale;
        static bool cplus, cblank;

        static int TypeF(int n)
        {
            switch (n)
            {
                default: return n;
                case RET1: return RET1;
                case REVERT: return REVERT;
                case GOTO: return GOTO;
                case STACK: return STACK;
                case X: case SLASH: case APOS: case H: case T: case TL: case TR: return NED;
                case F: case I: case IM: case A: case AW: case O: case OM: case L:
                case E: case EE: case D: case G: case GE: case Z: case ZM:
                    return ED;
            }
        }

        static void FmtBg()
        {
            workdone = false; cp = rp = pc = cursor = 0;
            cnt[0] = ret[0] = 0;
        }

        /// <summary>do_fio for one item; item == null means "end of list" (en_fio).</summary>
        static int DoFio(ref Val v, bool end)
        {
            for (; ; )
            {
                ref Syl p = ref syl[pc];
                switch (TypeF(p.Op))
                {
                    default:
                        throw new IoErr(100, "do_fio: unknown code " + p.Op);
                    case NED:
                        if (DoNed(ref p) != 0) { pc++; continue; }
                        pc++;
                        return 0;
                    case ED:
                        if (cnt[cp] <= 0) { cp--; pc++; continue; }
                        if (end) return DoEnd();
                        cnt[cp]--;
                        workdone = true;
                        int n = DoEd(ref p, ref v);
                        if (n > 0) throw new IoErr(n, "fmt");
                        if (n < 0) throw new IoErr(-1, "fmt");
                        return 0;
                    case STACK:
                        if (cp + 1 >= cnt.Length) throw new IoErr(100, "format nested too deeply");
                        cnt[++cp] = p.P1;
                        pc++;
                        continue;
                    case RET1:
                        if (rp + 1 >= ret.Length) throw new IoErr(100, "format nested too deeply");
                        ret[++rp] = p.P1;
                        pc++;
                        continue;
                    case GOTO:
                        if (--cnt[cp] <= 0) { cp--; rp--; pc++; continue; }
                        pc = 1 + ret[rp--];
                        continue;
                    case REVERT:
                        rp = cp = 0;
                        pc = p.P1;
                        if (end) return DoEnd();
                        if (!workdone) return 0; // no edit descriptor at all: libf2c drops the item
                        int r = DoRevert();
                        if (r != 0) return r;
                        continue;
                    case COLON:
                        if (end) return DoEnd();
                        pc++;
                        continue;
                    case NONL: nonl = true; pc++; continue;
                    case S: case SS: cplus = false; pc++; continue;
                    case SP: cplus = true; pc++; continue;
                    case P: scale = p.P1; pc++; continue;
                    case BN: cblank = false; pc++; continue;
                    case BZ: cblank = true; pc++; continue;
                }
            }
        }

        // NED returns nonzero to go on to the next format item (libf2c: (*f__doned)(p) != 0).
        static int DoNed(ref Syl p) => reading ? RdNed(ref p) : WNed(ref p);
        static int DoEd(ref Syl p, ref Val v) => reading ? RdEd(ref p, ref v) : WEd(ref p, ref v);

        // ======================= output (wrtfmt.c, wref.c) =======================

        static int MvCur()
        {
            int cur = cursor;
            cursor = 0;
            if (!external)
            {
                if (cur < 0)
                {
                    if (hiwater < recpos) hiwater = recpos;
                    recpos += cur;
                    icptr += cur;
                    if (recpos < 0) throw new IoErr(110, "left off");
                }
                else if (cur > 0)
                {
                    if (recpos + cur >= icirlen) throw new IoErr(110, "recend");
                    if (hiwater <= recpos)
                        for (; cur > 0; cur--) PutN((byte)' ');
                    else if (hiwater <= recpos + cur)
                    {
                        cur -= hiwater - recpos;
                        icptr += hiwater - recpos;
                        recpos = hiwater;
                        for (; cur > 0; cur--) PutN((byte)' ');
                    }
                    else
                    {
                        icptr += cur;
                        recpos += cur;
                    }
                }
                return 0;
            }
            if (cur > 0)
            {
                if (hiwater <= recpos)
                    for (; cur > 0; cur--) PutN((byte)' ');
                else if (hiwater <= recpos + cur)
                {
                    cur -= hiwater - recpos;
                    recpos = hiwater;
                    for (; cur > 0; cur--) PutN((byte)' ');
                }
                else recpos += cur;
            }
            else if (cur < 0)
            {
                if (cur + recpos < 0) throw new IoErr(110, "left off");
                if (hiwater < recpos) hiwater = recpos;
                recpos += cur;
            }
            return 0;
        }

        static void PutStr(string s) { foreach (char c in s) PutN((byte)c); }

        static int WrtZ(byte[] n, int w, int minlen)
        {
            const string hex = "0123456789ABCDEF";
            int len = n.Length - 1;
            // little endian: most significant byte last
            int s = len, se = 0, i = -1;
            for (; ; s += i)
                if (s == se || n[s] != 0) break;
            int w1 = (i * (se - s) << 1) + 1;
            if ((n[s] & 0xf0) != 0) w1++;
            if (w1 > w)
                for (int k = 0; k < w; k++) PutN((byte)'*');
            else
            {
                if ((minlen -= w1) > 0) w1 += minlen;
                while (--w >= w1) PutN((byte)' ');
                while (--minlen >= 0) PutN((byte)'0');
                if ((n[s] & 0xf0) == 0)
                {
                    PutN((byte)hex[n[s] & 0xf]);
                    if (s == se) return 0;
                    s += i;
                }
                for (; ; s += i)
                {
                    PutN((byte)hex[n[s] >> 4 & 0xf]);
                    PutN((byte)hex[n[s] & 0xf]);
                    if (s == se) break;
                }
            }
            return 0;
        }

        /// <summary>f__icvt: digits of |value| in the given base.</summary>
        static string Icvt(long value, out int sign, int b)
        {
            ulong u;
            if (value > 0) { u = (ulong)value; sign = 0; }
            else if (value < 0) { u = (ulong)(-value); sign = 1; }
            else { sign = 0; return "0"; }
            var buf = new char[24];
            int i = buf.Length;
            do { buf[--i] = (char)('0' + (int)(u % (ulong)b)); u /= (ulong)b; } while (u > 0);
            return new string(buf, i, buf.Length - i);
        }

        static long IntOfLen(in Val v)
        {
            long x = v.AsInt();
            // libf2c picks integer/char/short by the item's byte length; 8-byte items without
            // Allow_TYQUAD fall to the short case.
            return v.Len switch { 4 => (int)x, 1 => (sbyte)x, 8 => v.K == VK.I8 ? x : (short)x, _ => (short)x };
        }

        static int WrtI(in Val v, int w, int b)
        {
            long x = IntOfLen(v);
            string ans = Icvt(x, out int sign, b);
            int ndigit = ans.Length;
            int spare = w - ndigit;
            if (sign != 0 || cplus) spare--;
            if (spare < 0)
                for (int i = 0; i < w; i++) PutN((byte)'*');
            else
            {
                for (int i = 0; i < spare; i++) PutN((byte)' ');
                if (sign != 0) PutN((byte)'-');
                else if (cplus) PutN((byte)'+');
                PutStr(ans);
            }
            return 0;
        }

        static int WrtIM(in Val v, int w, int m, int b)
        {
            long x = IntOfLen(v);
            string ans = Icvt(x, out int sign, b);
            int ndigit = ans.Length, xsign = (sign != 0 || cplus) ? 1 : 0, spare;
            if (ndigit + xsign > w || m + xsign > w)
            {
                for (int i = 0; i < w; i++) PutN((byte)'*');
                return 0;
            }
            if (x == 0 && m == 0)
            {
                for (int i = 0; i < w; i++) PutN((byte)' ');
                return 0;
            }
            spare = ndigit >= m ? w - ndigit - xsign : w - m - xsign;
            for (int i = 0; i < spare; i++) PutN((byte)' ');
            if (sign != 0) PutN((byte)'-');
            else if (cplus) PutN((byte)'+');
            for (int i = 0; i < m - ndigit; i++) PutN((byte)'0');
            PutStr(ans);
            return 0;
        }

        static int WrtAP(int si)
        {
            if (cursor != 0) MvCur();
            string s = fmtbuf;
            char quote = s[si++];
            for (; si < s.Length; si++)
            {
                if (s[si] != quote) PutN((byte)s[si]);
                else if (Ch(s, ++si) == quote) PutN((byte)s[si]);
                else return 1;
            }
            return 1;
        }

        static int WrtH(int a, int si)
        {
            if (cursor != 0) MvCur();
            while (a-- > 0) PutN((byte)fmtbuf[si++]);
            return 1;
        }

        static int WrtL(long x, int len)
        {
            for (int i = 0; i < len - 1; i++) PutN((byte)' ');
            PutN(x != 0 ? (byte)'T' : (byte)'F');
            return 0;
        }

        static int WrtA(byte[] p)
        {
            foreach (var c in p) PutN(c);
            return 0;
        }

        static int WrtAW(byte[] p, int w)
        {
            int len = p.Length, k = 0;
            while (w > len) { w--; PutN((byte)' '); }
            while (w-- > 0) PutN(p[k++]);
            return 0;
        }

        /// <summary>printf("%#.*E", d, x): one digit, point, d digits, E, sign, 2+ exponent digits.</summary>
        internal static string PrintfE(double x, int d)
        {
            if (double.IsNaN(x)) return "NAN";
            if (double.IsInfinity(x)) return x > 0 ? "INF" : "-INF";
            string r = x.ToString("E" + d, CultureInfo.InvariantCulture); // d.dddE+xxx
            int ei = r.IndexOf('E');
            string mant = r.Substring(0, ei);
            int ex = int.Parse(r.Substring(ei + 1), CultureInfo.InvariantCulture);
            if (d == 0) mant += ".";
            return mant + "E" + (ex < 0 ? "-" : "+") + Math.Abs(ex).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>printf("%#.*f", d, x).</summary>
        internal static string PrintfF(double x, int d)
        {
            if (double.IsNaN(x)) return "nan";
            if (double.IsInfinity(x)) return x > 0 ? "inf" : "-inf";
            string r = x.ToString("F" + d, CultureInfo.InvariantCulture);
            if (d == 0) r += ".";
            return r;
        }

        static int WrtE(in Val v, int w, int d, int e)
        {
            int e0 = e, d1, delta, e1, i, sign, signspace;
            double dd;
            if (e <= 0) e = 2;
            if (scale != 0)
            {
                if (scale >= d + 2 || scale <= -d) goto nogood;
            }
            if (scale <= 0) --d;
            dd = v.AsReal();
            if (dd < 0.0) { signspace = sign = 1; dd = -dd; }
            else
            {
                sign = 0;
                signspace = cplus ? 1 : 0;
                if (dd == 0) dd = 0.0; // avoid -0
            }
            delta = w - (2 + 2 + signspace + d + e);
            if (delta < 0) goto nogood;
            if (scale < 0) d += scale;
            if (d > FMAX) { d1 = d - FMAX; d = FMAX; }
            else d1 = 0;
            var buf = new StringBuilder(PrintfE(dd, d));
            if (!char.IsDigit(buf[0]))
            {
                // NaN, Infinity
                if (buf[0] == 'n' || buf[0] == 'N') signspace = 0;
                delta = w - buf.Length - signspace;
                if (delta < 0) goto nogood;
                while (--delta >= 0) PutN((byte)' ');
                if (signspace != 0) PutN(sign != 0 ? (byte)'-' : (byte)'+');
                PutStr(buf.ToString());
                return 0;
            }
            int se = d + 3;
            {
                string expo;
                if (dd != 0)
                {
                    int ev = int.Parse(buf.ToString(se, buf.Length - se), CultureInfo.InvariantCulture) + 1 - scale;
                    expo = (ev < 0 ? "-" : "+") + Math.Abs(ev).ToString("00", CultureInfo.InvariantCulture);
                }
                else expo = "+00";
                buf.Length = se;
                buf.Append(expo);
            }
            int s = ++se;
            char B(int k) => k < buf.Length ? buf[k] : '\0';
            if (e < 2)
            {
                if (B(s) != '0') goto nogood;
            }
            if (B(s + 2) != '\0')
            {
                // 3 significant digits in the exponent
                if (e0 == 0)
                {
                    // drop the E: "1.0E+100" prints as "1.0+100"
                    buf.Remove(s - 2, 1);
                    e1 = 2;
                    s = buf.Length; // only used by the shift loop below, which this case skips
                }
                else if (e0 >= 0) goto shift;
                else e1 = e;
            }
            else goto shift;
            goto doneshift;
        shift:
            for (s += 2, e1 = 2; B(s) != '\0'; ++e1, ++s)
                if (e1 >= e) goto nogood;
            doneshift:
            while (--delta >= 0) PutN((byte)' ');
            if (signspace != 0) PutN(sign != 0 ? (byte)'-' : (byte)'+');
            s = 0;
            i = scale;
            if (scale <= 0)
            {
                PutN((byte)'.');
                for (; i < 0; ++i) PutN((byte)'0');
                PutN((byte)buf[s]);
                s += 2;
            }
            else if (scale > 1)
            {
                PutN((byte)buf[s]);
                s += 2;
                while (--i > 0) PutN((byte)buf[s++]);
                PutN((byte)'.');
            }
            if (d1 != 0)
            {
                se -= 2;
                while (s < se) PutN((byte)buf[s++]);
                se += 2;
                do PutN((byte)'0'); while (--d1 > 0);
            }
            while (s < se) PutN((byte)buf[s++]);
            if (e < 2) PutN((byte)B(s + 1));
            else
            {
                while (++e1 <= e) PutN((byte)'0');
                while (B(s) != '\0') PutN((byte)buf[s++]);
            }
            return 0;
        nogood:
            while (--w >= 0) PutN((byte)'*');
            return 0;
        }

        static int WrtF(double x, int w, int d)
        {
            int d1, sign, n;
            if (d < MAXFRACDIGS) d1 = 0;
            else { d1 = d - MAXFRACDIGS; d = MAXFRACDIGS; }
            if (x < 0.0) { x = -x; sign = 1; }
            else { sign = 0; if (x == 0) x = 0.0; }
            if ((n = scale) != 0)
            {
                if (n > 0) do x *= 10.0; while (--n > 0);
                else do x *= 0.1; while (++n < 0);
            }
            string buf = PrintfF(x, d);
            int b = 0;
            n = buf.Length + d1;
            if (buf[0] == '0' && d != 0) { ++b; --n; }
            if (sign == 1)
            {
                // check for all zeros
                int k = b;
                for (; ; )
                {
                    while (k < buf.Length && buf[k] == '0') k++;
                    if (k < buf.Length && buf[k] == '.') { k++; continue; }
                    if (k >= buf.Length) sign = 0;
                    break;
                }
            }
            if (sign != 0 || cplus) ++n;
            if (n > w)
            {
                while (--w >= 0) PutN((byte)'*');
                return 0;
            }
            for (w -= n; --w >= 0;) PutN((byte)' ');
            if (sign != 0) PutN((byte)'-');
            else if (cplus) PutN((byte)'+');
            for (; b < buf.Length; b++) PutN((byte)buf[b]);
            while (--d1 >= 0) PutN((byte)'0');
            return 0;
        }

        static int WrtG(in Val v, int w, int d, int e)
        {
            double up = 1, x;
            int i = 0, oldscale, n;
            x = v.AsReal();
            if (x < 0) x = -x;
            if (x < .1)
            {
                if (x != 0.0) return WrtE(v, w, d, e);
                i = 1;
                goto have_i;
            }
            for (; i <= d; i++, up *= 10)
            {
                if (x >= up) continue;
                goto have_i;
            }
            return WrtE(v, w, d, e);
        have_i:
            oldscale = scale;
            scale = 0;
            n = e == 0 ? 4 : e + 2;
            i = WrtF(v.AsReal(), w - n, d - i);
            for (int j = 0; j < n; j++) PutN((byte)' ');
            scale = oldscale;
            return i;
        }

        static int WEd(ref Syl p, ref Val v)
        {
            if (cursor != 0) MvCur();
            switch (p.Op)
            {
                default: throw new IoErr(100, "w_ed, unexpected code: " + p.Op);
                case I: return WrtI(v, p.P1, 10);
                case IM: return WrtIM(v, p.P1, p.P2a, 10);
                case O: return WrtI(v, p.P1, 8);
                case OM: return WrtIM(v, p.P1, p.P2a, 8);
                case L: return WrtL(v.AsInt(), p.P1);
                case A: return WrtA(v.Bytes());
                case AW: return WrtAW(v.Bytes(), p.P1);
                case D: case E: case EE: return WrtE(v, p.P1, p.P2a, p.P2b);
                case G: case GE: return WrtG(v, p.P1, p.P2a, p.P2b);
                case F: return WrtF(v.AsReal(), p.P1, p.P2a);
                case Z: return WrtZ(v.Bytes(), p.P1, 0);
                case ZM: return WrtZ(v.Bytes(), p.P1, p.P2a);
            }
        }

        static int WNed(ref Syl p)
        {
            switch (p.Op)
            {
                default: throw new IoErr(100, "w_ned, unexpected code: " + p.Op);
                case SLASH: return DoNewRec();
                case T: cursor = p.P1 - recpos - 1; return 1;
                case TL:
                    cursor -= p.P1;
                    if (cursor < -recpos) cursor = -recpos; // TL1000, 1X
                    return 1;
                case TR: case X: cursor += p.P1; return 1;
                case APOS: return WrtAP(p.S);
                case H: return WrtH(p.P1, p.S);
            }
        }

        // ======================= input (rdfmt.c) =======================

        static int RdZ(ref Val v, int w)
        {
            int len = v.Len;
            var sb = new List<byte>();
            int bad = 0, ch;
            static int Hex(int c) => c >= '0' && c <= '9' ? c - '0' + 1 : c >= 'A' && c <= 'F' ? c - 'A' + 11 : c >= 'a' && c <= 'f' ? c - 'a' + 11 : 0;
            while (w != 0)
            {
                if ((ch = GetN()) < 0) return ch;
                if (ch == ',' || ch == '\n') break;
                w--;
                if (ch > ' ')
                {
                    if (Hex(ch) == 0) bad++;
                    sb.Add((byte)ch);
                }
            }
            if (bad != 0) return 115;
            // keep the last 2*len hex digits
            int skip = Math.Max(0, sb.Count - 2 * len);
            var b = new byte[Math.Max(len, 1)];
            int bi = 0;
            for (int k = sb.Count - 1; k >= skip && bi < len; k -= 2)
            {
                int lo = Hex(sb[k]) - 1;
                int hi = k - 1 >= skip ? Hex(sb[k - 1]) - 1 : 0;
                b[bi++] = (byte)(hi << 4 | lo);
            }
            v.SetBytes(b);
            return 0;
        }

        static void StoreInt(ref Val v, long x)
        {
            switch (v.K)
            {
                case VK.R4: v.D = BitConverter.Int32BitsToSingle((int)x); break;
                case VK.R8: v.D = BitConverter.Int64BitsToDouble((short)x); break;
                case VK.I1: case VK.L1: v.I = (sbyte)x; break;
                case VK.I2: case VK.L2: v.I = (short)x; break;
                case VK.I8: v.I = x; break;
                case VK.Ch: v.SetBytes(BitConverter.GetBytes((int)x)); break;
                default: v.I = (int)x; break;
            }
        }

        static int RdI(ref Val v, int w, int b)
        {
            int ch, sign;
            long x = 0;
            if (w <= 0) goto have_x;
            for (; ; )
            {
                if ((ch = GetN()) < 0) return ch;
                if (ch != ' ') break;
                if (--w == 0) goto have_x;
            }
            sign = 0;
            switch (ch)
            {
                case ',': case '\n': w = 0; goto have_x;
                case '-': sign = 1; break;
                case '+': break;
                default:
                    if (ch >= '0' && ch <= '9') { x = ch - '0'; break; }
                    goto have_x;
            }
            while (--w != 0)
            {
                if ((ch = GetN()) < 0) return ch;
                if (ch >= '0' && ch <= '9') { x = x * b + ch - '0'; continue; }
                if (ch != ' ')
                {
                    if (ch == '\n' || ch == ',') w = 0;
                    break;
                }
                if (cblank) x *= b;
            }
            if (sign != 0) x = -x;
            have_x:
            StoreInt(ref v, x);
            if (w != 0)
            {
                while (--w != 0) if ((ch = GetN()) < 0) return ch;
                return 115;
            }
            return 0;
        }

        static int RdL(ref Val v, int w)
        {
            int ch, dot, lv;
            if (w <= 0) goto bad;
            for (; ; )
            {
                if ((ch = GetN()) < 0) return ch;
                --w;
                if (ch != ' ') break;
                if (w == 0) goto bad;
            }
            dot = 0;
        retry:
            switch (ch)
            {
                case '.':
                    if (dot++ != 0 || w == 0) goto bad;
                    if ((ch = GetN()) < 0) return ch;
                    --w;
                    goto retry;
                case 't': case 'T': lv = 1; break;
                case 'f': case 'F': lv = 0; break;
                case ',': case '\n': return 116;
                default: goto bad;
            }
            StoreInt(ref v, lv);
            while (w-- > 0)
            {
                if ((ch = GetN()) < 0) return ch;
                if (ch == ',' || ch == '\n') break;
            }
            return 0;
        bad:
            for (; w > 0; --w) if ((ch = GetN()) < 0) return ch;
            return 116;
        }

        static bool IsDigit(int c) => c >= '0' && c <= '9';

        static int RdF(ref Val v, int w, int d)
        {
            var s = new StringBuilder();
            int ch = 0, scale1, se = 0, neg = 0;
            long e, exp = -d;
            double x = 0.0;
            const int spe = FMAX;
            do
            {
                if ((ch = GetN()) < 0) return ch;
                w--;
            } while (ch == ' ' && w != 0);
            if (ch == '-' || ch == '+')
            {
                if (ch == '-') neg = 1;
                if (w == 0) goto zero;
                --w;
                if ((ch = GetN()) < 0) return ch;
            }
            for (; ; )
            {
                while (ch == ' ')
                {
                    if (w-- == 0) goto zero;
                    if ((ch = GetN()) < 0) return ch;
                }
                while (ch == '0')
                {
                    if (w-- == 0) goto zero;
                    if ((ch = GetN()) < 0) return ch;
                }
                if (ch == ' ' && cblank) continue;
                break;
            }
            scale1 = scale;
            for (; ; )
            {
                if (IsDigit(ch)) { if (s.Length < spe) s.Append((char)ch); else ++exp; }
                else if (ch == ' ') { if (cblank) { if (s.Length < spe) s.Append('0'); else ++exp; } }
                else break;
                if (w-- == 0) goto done;
                if ((ch = GetN()) < 0) return ch;
            }
            if (ch == '.')
            {
                exp += d;
                if (w-- == 0) goto done;
                if ((ch = GetN()) < 0) return ch;
                if (s.Length == 0)
                {
                    // no digits yet: leading zeros after the point only move the exponent
                    for (; ; )
                    {
                        if (ch == '0') --exp;
                        else if (ch == ' ') { if (cblank) --exp; }
                        else break;
                        if (w-- == 0) goto done;
                        if ((ch = GetN()) < 0) return ch;
                    }
                }
                for (; ; )
                {
                    if (IsDigit(ch)) { if (s.Length < spe) { s.Append((char)ch); --exp; } }
                    else if (ch == ' ') { if (cblank && s.Length < spe) { s.Append('0'); --exp; } }
                    else break;
                    if (w-- == 0) goto done;
                    if ((ch = GetN()) < 0) return ch;
                }
            }
            bool expo = false;
            switch (ch)
            {
                case '-': se = 1; goto signonly;
                case '+': se = 0; goto signonly;
                case 'e': case 'E': case 'd': case 'D':
                    if (w-- == 0) goto bad;
                    if ((ch = GetN()) < 0) return ch;
                    while (ch == ' ')
                    {
                        if (w-- == 0) goto bad;
                        if ((ch = GetN()) < 0) return ch;
                    }
                    se = 0;
                    if (ch == '-') { se = 1; goto signonly; }
                    if (ch == '+') goto signonly;
                    expo = true;
                    break;
                signonly:
                    if (w-- == 0) goto bad;
                    if ((ch = GetN()) < 0) return ch;
                    expo = true;
                    break;
            }
            if (expo)
            {
                while (ch == ' ')
                {
                    if (w-- == 0) goto bad;
                    if ((ch = GetN()) < 0) return ch;
                }
                if (!IsDigit(ch)) goto bad;
                e = ch - '0';
                for (; ; )
                {
                    if (w-- == 0) { ch = '\n'; break; }
                    if ((ch = GetN()) < 0) return ch;
                    if (!IsDigit(ch))
                    {
                        if (ch == ' ')
                        {
                            if (cblank) ch = '0';
                            else continue;
                        }
                        else break;
                    }
                    e = 10 * e + ch - '0';
                    if (e > EXPMAX && s.Length > 0) goto bad;
                }
                if (se != 0) exp -= e; else exp += e;
                scale1 = 0;
            }
            if (ch != '\n' && ch != ',') goto bad;
        done:
            if (s.Length > 0)
            {
                int k = s.Length;
                while (s[k - 1] == '0') { --k; ++exp; }
                s.Length = k;
                exp -= scale1;
                string num = s.ToString() + (exp != 0 ? "e" + exp.ToString(CultureInfo.InvariantCulture) : "");
                x = double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (neg != 0) x = -x;
            }
        zero:
            StoreReal(ref v, x);
            return 0;
        bad:
            return 115;
        }

        static void StoreReal(ref Val v, double x)
        {
            switch (v.K)
            {
                case VK.R4: v.D = (float)x; break;
                case VK.R8: v.D = x; break;
                case VK.I4: case VK.L4: v.I = BitConverter.SingleToInt32Bits((float)x); break;
                case VK.I8: v.I = BitConverter.DoubleToInt64Bits(x); break;
                default: v.I = 0; break;
            }
        }

        static int RdA(ref Val v)
        {
            int len = v.Len, ch;
            var b = new byte[len];
            for (int i = 0; i < len; i++)
            {
                if ((ch = GetN()) < 0) return ch;
                b[i] = (byte)(ch != '\n' ? ch : ' ');
            }
            v.SetBytes(b);
            return 0;
        }

        static int RdAW(ref Val v, int w)
        {
            int len = v.Len, ch;
            var b = new byte[len];
            if (w >= len)
            {
                for (int i = 0; i < w - len; i++) if ((ch = GetN()) < 0) return ch;
                for (int i = 0; i < len; i++)
                {
                    if ((ch = GetN()) < 0) return ch;
                    b[i] = (byte)(ch != '\n' ? ch : ' ');
                }
            }
            else
            {
                int i = 0;
                for (; i < w; i++)
                {
                    if ((ch = GetN()) < 0) return ch;
                    b[i] = (byte)(ch != '\n' ? ch : ' ');
                }
                for (; i < len; i++) b[i] = (byte)' ';
            }
            v.SetBytes(b);
            return 0;
        }

        static int RdH(int n)
        {
            // libf2c reads into the format itself; formats are constants here, so just skip
            for (int i = 0; i < n; i++) { int ch = GetN(); if (ch < 0) return ch; }
            return 1;
        }

        static int RdPOS(int si)
        {
            string s = fmtbuf;
            char quote = s[si++];
            for (; si < s.Length; si++)
            {
                if (s[si] == quote && Ch(s, si + 1) != quote) break;
                int ch = GetN();
                if (ch < 0) return ch;
            }
            return 1;
        }

        static int RdEd(ref Syl p, ref Val v)
        {
            int ch;
            for (; cursor > 0; cursor--) if ((ch = GetN()) < 0) return ch;
            if (cursor < 0)
            {
                if (recpos + cursor < 0) cursor = -recpos;
                BackUp(cursor);
                recpos += cursor;
                cursor = 0;
            }
            switch (p.Op)
            {
                default: throw new IoErr(100, "rd_ed, unexpected code: " + p.Op);
                case IM: case I: ch = RdI(ref v, p.P1, 10); break;
                case OM: case O: ch = RdI(ref v, p.P1, 8); break;
                case L: ch = RdL(ref v, p.P1); break;
                case A: ch = RdA(ref v); break;
                case AW: ch = RdAW(ref v, p.P1); break;
                case E: case EE: case D: case G: case GE: case F: ch = RdF(ref v, p.P1, p.P2a); break;
                case ZM: case Z: ch = RdZ(ref v, p.P1); break;
            }
            return ch;
        }

        static int RdNed(ref Syl p)
        {
            switch (p.Op)
            {
                default: throw new IoErr(100, "rd_ned, unexpected code: " + p.Op);
                case APOS: return RdPOS(p.S);
                case H: return RdH(p.P1);
                case SLASH: return DoNewRec();
                case TR: case X: cursor += p.P1; return 1;
                case T: cursor = p.P1 - recpos - 1; return 1;
                case TL:
                    cursor -= p.P1;
                    if (cursor < -recpos) cursor = -recpos;
                    return 1;
            }
        }
    }
}
