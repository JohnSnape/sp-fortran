using System;
using System.IO;

namespace SpFortran.Runtime
{
    // Unformatted sequential (libf2c sue.c, uio.c), unformatted direct (due.c), formatted direct
    // (dfe.c) I/O, and INQUIRE (inquire.c).
    //
    // An unformatted sequential record is a 4-byte little-endian length, the data, and the length
    // again, so BACKSPACE can find the record start. A direct-access record is RECL bytes at
    // (REC - 1) * RECL. Formatted direct records are padded with blanks to RECL and have no newline.
    internal static partial class Fio
    {
        static long recloc;   // file position of the length word of the record being written
        static int reclen;    // length of the unformatted sequential record

        static void CheckSeekable(Unit u, int code, string where)
        {
            if (!u.S.CanSeek) throw new IoErr(code, where);
        }

        internal static void StartUnf(int unit, bool read, int rec, bool direct)
        {
            reading = read; external = true; formatted = false; sequential = !direct; listio = false;
            fmtbuf = null;
            if (unit < 0 || unit >= 100) throw new IoErr(101, "startio");
            var u = curunit = GetUnit(unit, read, false);
            if (u.Formatted) throw new IoErr(103, direct ? "cdue" : "sue");
            if (direct)
            {
                if (!u.Direct) throw new IoErr(104, "due");
                if (rec <= 0) throw new IoErr(130, "due");
                if (read) u.NowReading(); else u.NowWriting();
                u.DropPushback();
                u.S.Seek((long)(rec - 1) * u.Recl, SeekOrigin.Begin);
                u.Uend = false;
                recpos = 0;
                return;
            }
            if (u.Direct) throw new IoErr(105, "sue");
            CheckSeekable(u, 103, "sue");
            recpos = 0;
            if (read)
            {
                u.NowReading();
                if (u.Uend) throw new IoErr(-1, "start");
                var b = new byte[4];
                if (ReadFull(u.S, b, 4) != 4) { u.Uend = true; throw new IoErr(-1, "start"); }
                reclen = BitConverter.ToInt32(b, 0);
            }
            else
            {
                u.NowWriting();
                reclen = 0;
                recloc = u.S.Position;
                u.S.Seek(4, SeekOrigin.Current);
            }
        }

        static int ReadFull(Stream s, byte[] b, int n)
        {
            int got = 0;
            while (got < n)
            {
                int k = s.Read(b, got, n - got);
                if (k <= 0) break;
                got += k;
            }
            return got;
        }

        static void UnfItem(ref Val v)
        {
            var u = curunit;
            int len = v.Len;
            if (sequential)
            {
                if (reading)
                {
                    recpos += len;
                    if (recpos > reclen) throw new IoErr(110, "do_us");
                    var b = new byte[len];
                    if (ReadFull(u.S, b, len) != len) throw new IoErr(-1, "do_us");
                    v.SetBytes(b);
                }
                else
                {
                    reclen += len;
                    var b = v.Bytes();
                    u.S.Write(b, 0, len);
                }
                return;
            }
            // direct (do_ud)
            recpos += len;
            if (recpos > u.Recl && u.Recl != 1) throw new IoErr(110, "do_ud");
            if (reading)
            {
                var b = new byte[len];
                // libf2c built without Pad_UDread: a short record is end of file, under ERR=
                if (ReadFull(u.S, b, len) != len) throw new IoErr(-1, "do_ud", true);
                v.SetBytes(b);
            }
            else
            {
                var b = v.Bytes();
                u.S.Write(b, 0, len);
            }
        }

        static int UnfEnd()
        {
            var u = curunit;
            if (sequential)
            {
                if (reading)
                {
                    u.S.Seek(reclen - recpos + 4, SeekOrigin.Current);
                    return 0;
                }
                var lb = BitConverter.GetBytes(reclen);
                u.S.Write(lb, 0, 4);
                u.S.Flush();
                long loc = u.S.Position;
                u.S.Seek(recloc, SeekOrigin.Begin);
                u.S.Write(lb, 0, 4);
                u.S.Seek(loc, SeekOrigin.Begin);
                return 0;
            }
            if (!reading) u.S.Flush();
            if (u.Recl == 1 || recpos == u.Recl) return 0;
            u.S.Seek(u.Recl - recpos, SeekOrigin.Current);
            return 0;
        }

        // ---------------- formatted direct (dfe.c) ----------------

        internal static void StartDfe(int unit, int rec, string fmt, bool read)
        {
            reading = read; external = true; formatted = true; sequential = false; listio = false;
            if (unit < 0 || unit >= 100) throw new IoErr(101, "startchk");
            var u = curunit = GetUnit(unit, read, true);
            if (!u.Formatted) throw new IoErr(102, "dfe");
            if (!u.Direct) throw new IoErr(104, "dfe");
            if (rec <= 0) throw new IoErr(130, "dfe");
            if (read) u.NowReading(); else u.NowWriting();
            u.DropPushback();
            u.S.Seek((long)u.Recl * (rec - 1), SeekOrigin.Begin);
            u.Uend = false;
            cursor = scale = recpos = hiwater = 0;
            nonl = false;
            cplus = false;
            cblank = u.BlankZero;
            ParsF(fmt);
            FmtBg();
        }

        static int YGetc()
        {
            var u = curunit;
            if (u.Uend) return -1;
            int ch = u.S.ReadByte();
            if (ch >= 0)
            {
                recpos++;
                return u.Recl >= recpos || u.Recl == 1 ? ch : ' ';
            }
            u.Uend = true;
            return -1;
        }

        static void YRsk()
        {
            var u = curunit;
            if (u.Uend || u.Recl <= recpos || u.Recl == 1) return;
            do u.S.ReadByte(); while (++recpos < u.Recl);
        }

        static void YRev()
        {
            if (recpos < hiwater) recpos = hiwater;
            if (curunit.Recl > 1)
                while (recpos < curunit.Recl) PutN((byte)' ');
            if (recpos != 0) PutBuf(false);
            recpos = 0;
        }

        // ---------------- what INQUIRE reports about unit numbers ----------------

        /// <summary>libf2c keeps a unit's FORM, RECL and BLANK after it is closed, and an unused
        /// unit reads as unformatted; INQUIRE reports those values.</summary>
        static readonly (bool fmt, int url, bool blank)[] ghost = InitGhost();

        static (bool, int, bool)[] InitGhost()
        {
            var g = new (bool, int, bool)[100];
            g[0] = g[5] = g[6] = (true, 0, false);
            return g;
        }

        internal static void Ghost(Unit u)
        {
            if (u.No >= 0 && u.No < 100) ghost[u.No] = (u.Formatted, u.Direct ? u.Recl : 0, u.BlankZero);
        }

        internal static Inq Inquire(int unit, string file, int flags)
        {
            var r = new Inq();
            Begin(flags);
            curunit = null;
            fmtbuf = null;
            try
            {
                Init();
                Unit p = null;
                int pno = -1;
                bool byfile = file != null;
                bool exists = false;
                string name = null;
                if (byfile)
                {
                    name = file.TrimEnd();
                    exists = File.Exists(name);
                    string full = SafeFull(name);
                    foreach (var kv in units)
                        if (kv.Value.Name != null && SafeFull(kv.Value.Name) == full) { p = kv.Value; pno = kv.Key; break; }
                }
                else if (unit >= 0 && unit < 100)
                {
                    pno = unit;
                    units.TryGetValue(unit, out p);
                }
                bool pExists = pno >= 0;   // libf2c: a unit table entry exists for every valid number
                (bool fmt, int url, bool blank) g = pExists ? ghost[pno] : (false, 0, false);
                bool open = p != null;
                r.Exist = byfile ? exists : pExists;
                r.Opened = open;
                if (pExists) r.Number = pno; else r.Number = byfile ? -1 : 0;
                r.Named = byfile || p != null && p.Name != null;
                if (byfile) r.Name = name;
                else if (p != null && p.Name != null) r.Name = p.Name;
                if (open) r.Access = p.Direct ? "DIRECT" : "SEQUENTIAL";
                r.Sequential = pExists && g.url > 0 ? "NO" : "YES";
                r.Direct = !pExists || g.url > 0 ? "YES" : "NO";
                r.Form = pExists && !g.fmt ? "UNFORMATTED" : "FORMATTED";
                r.Formatted = pExists && !g.fmt ? "NO" : "YES";
                r.Unformatted = pExists && !g.fmt ? "YES" : pExists ? "NO" : "UNKNOWN";
                if (pExists) r.Recl = g.url;
                if (open && p.Direct && p.Recl > 0) r.Nextrec = (int)(p.S.Position / p.Recl + 1);
                if (pExists && g.fmt) r.Blank = g.blank ? "ZERO" : "NULL";
            }
            catch (IoErr e) { Fail(e); }
            r.Iostat = status;
            status = 0;
            return r;
        }

        static string SafeFull(string n)
        {
            try { return Path.GetFullPath(n); } catch (Exception) { return n; }
        }
    }

    /// <summary>The answers to an INQUIRE; null / absent means "leave the variable alone",
    /// as libf2c does.</summary>
    public sealed class Inq
    {
        public bool Exist, Opened, Named;
        public int Number;
        public int? Recl, Nextrec;
        public string Name, Access, Sequential, Direct, Form, Formatted, Unformatted, Blank;
        public int Iostat;
    }
}
