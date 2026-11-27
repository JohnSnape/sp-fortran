using System;
using System.IO;

namespace SpFortran.Runtime
{
    // OPEN, CLOSE, REWIND, BACKSPACE, ENDFILE (after libf2c open.c, close.c, rewind.c, backspac.c,
    // endfile.c). Sequential formatted files only so far; direct and unformatted access come later.
    internal static partial class Fio
    {
        internal static void BeginStmt(int flags) => Begin(flags);

        internal static void FailStart(IoErr e) => Fail(e);

        static int FileStmt(int flags, Action body)
        {
            Begin(flags);
            curunit = null;
            fmtbuf = null;
            try { body(); }
            catch (IoErr e) { Fail(e); }
            catch (IOException e) { Fail(new IoErr(126, e.Message)); }
            catch (UnauthorizedAccessException e) { Fail(new IoErr(126, e.Message)); }
            int r = status;
            status = 0;
            return r;
        }

        static string Up(string s) => s?.Trim().ToUpperInvariant();

        internal static int Open(int unit, string file, string status_, string access, string form, int recl, string blank, int flags)
        {
            return FileStmt(flags, () =>
            {
                Init();
                if (unit < 0 || unit >= 100) throw new IoErr(101, "open");
                string st = Up(status_) ?? "UNKNOWN";
                string acc = Up(access) ?? "SEQUENTIAL";
                bool direct = acc == "DIRECT";
                if (direct && recl <= 0) throw new FortranError("OPEN: ACCESS='DIRECT' needs RECL= (unit " + unit + ")");
                // libf2c: with no FORM=, a file with a record length is unformatted
                string fm = Up(form) ?? (recl > 0 ? "UNFORMATTED" : "FORMATTED");
                bool formattedFile = fm.StartsWith("F");
                string name = file?.TrimEnd();
                if (units.TryGetValue(unit, out var old))
                {
                    if (name == null || old.Name != null && Path.GetFullPath(old.Name) == Path.GetFullPath(name))
                    {
                        // re-OPEN of a connected unit just changes BLANK=
                        if (blank != null) old.BlankZero = Up(blank) == "ZERO";
                        return;
                    }
                    CloseUnit(old, "KEEP");
                }
                bool scratch = st == "SCRATCH";
                if (name == null || name.Length == 0)
                    name = scratch ? Path.GetTempFileName() : "fort." + unit;
                FileMode mode;
                switch (st)
                {
                    case "OLD":
                        if (!File.Exists(name)) throw new IoErr(2, "open: " + name + ": No such file or directory");
                        mode = FileMode.Open;
                        break;
                    case "NEW":
                        if (File.Exists(name)) throw new IoErr(128, "open");
                        mode = FileMode.CreateNew;
                        break;
                    case "SCRATCH":
                    case "REPLACE":
                        mode = FileMode.Create;
                        break;
                    default:
                        mode = FileMode.OpenOrCreate;
                        break;
                }
                var fs = new FileStream(name, mode, FileAccess.ReadWrite, FileShare.ReadWrite);
                var nu = new Unit
                {
                    No = unit, Name = name, S = fs, Scratch = scratch, Recl = recl,
                    BlankZero = Up(blank) == "ZERO", Formatted = formattedFile, Direct = direct,
                };
                if (acc == "APPEND") fs.Seek(0, SeekOrigin.End);
                units[unit] = nu;
                Ghost(nu);
            });
        }

        static void CloseUnit(Unit u, string st)
        {
            if (u.No == 0 || u.No == 5 || u.No == 6)
            {
                u.S.Flush();
                return;
            }
            u.TruncateIfWritten();
            u.S.Dispose();
            units.Remove(u.No);
            if (u.Scratch || st == "DELETE") File.Delete(u.Name);
        }

        internal static int Close(int unit, string status_, int flags)
        {
            return FileStmt(flags, () =>
            {
                Init();
                if (units.TryGetValue(unit, out var u)) CloseUnit(u, Up(status_) ?? "KEEP");
            });
        }

        internal static int Rewind(int unit, int flags)
        {
            return FileStmt(flags, () =>
            {
                Init();
                if (!units.TryGetValue(unit, out var u)) return;
                curunit = u;
                if (!u.S.CanSeek) return;
                u.TruncateIfWritten();
                u.NowReading();
                u.DropPushback();
                u.S.Seek(0, SeekOrigin.Begin);
                u.Uend = u.EofPending = false;
            });
        }

        internal static int Backspace(int unit, int flags)
        {
            return FileStmt(flags, () =>
            {
                Init();
                if (!units.TryGetValue(unit, out var u)) return;
                curunit = u;
                if (!u.S.CanSeek) throw new IoErr(106, "backspace");
                u.TruncateIfWritten();
                u.NowReading();
                if (u.Uend) { u.Uend = u.EofPending = false; return; }
                if (u.Direct)
                {
                    long x = u.S.Position;
                    if (x % u.Recl == 0) x--;
                    x = Math.Max(0, x / u.Recl * u.Recl);
                    u.S.Seek(x, SeekOrigin.Begin);
                    return;
                }
                if (!u.Formatted)
                {
                    u.DropPushback();
                    u.S.Seek(-4, SeekOrigin.Current);
                    var lb = new byte[4];
                    ReadFull(u.S, lb, 4);
                    int n = BitConverter.ToInt32(lb, 0);
                    u.S.Seek(-n - 8, SeekOrigin.Current);
                    return;
                }
                // position after the previous record's newline, before the one before it
                long pos = u.S.Position;
                if (u.HasPushback) { pos -= u.PushbackCount; u.DropPushback(); }
                pos = Math.Max(0, pos);
                long p = pos - 1;
                var one = new byte[1];
                // skip the newline (and CR) ending the record we're backing over
                p = SkipBack(u.S, p, '\n');
                if (p >= 0) { u.S.Position = p; one[0] = (byte)u.S.ReadByte(); if (one[0] == '\r') p--; }
                while (p >= 0)
                {
                    u.S.Position = p;
                    one[0] = (byte)u.S.ReadByte();
                    if (one[0] == '\n') break;
                    p--;
                }
                u.S.Position = p + 1;
            });
        }

        static long SkipBack(Stream s, long p, char c)
        {
            if (p < 0) return p;
            var one = new byte[1];
            s.Position = p;
            one[0] = (byte)s.ReadByte();
            return one[0] == c ? p - 1 : p;
        }

        internal static int Endfile(int unit, int flags)
        {
            return FileStmt(flags, () =>
            {
                Init();
                if (unit < 0 || unit >= 100) throw new IoErr(101, "endfile");
                if (!units.TryGetValue(unit, out var u))
                {
                    // libf2c f_end: an unconnected unit just gets an empty fort.N, still unconnected
                    using (new FileStream("fort." + unit, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { }
                    return;
                }
                curunit = u;
                if (u.S.CanSeek) { u.S.Flush(); u.S.SetLength(u.S.Position); }
                u.Uend = true;
            });
        }
    }
}
