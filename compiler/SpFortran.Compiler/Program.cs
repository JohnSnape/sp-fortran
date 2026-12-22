using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SpFortran.Compiler
{
    /// <summary>spfortran OUTPUT-FOLDER FILE.f [FILE2.f ...] [--save] [--long-lines]
    /// Compiles the Fortran 77 files (one program: a main program plus its subprograms) into
    /// OUTPUT-FOLDER\NAME.cs, NAME being the first file's name. Errors go to standard error as
    /// "file(line): error SF0001: message", which Visual Studio understands.
    /// --save: every local variable keeps its value between calls (as if SAVEd), like old
    /// compilers that gave all variables static storage.
    /// --long-lines: statements may run past column 72.
    /// --free: read every file as free-form source (files ending .f90, .f95, .f03, .f08 always are).</summary>
    public static class Driver
    {
        public static bool SaveAll;

        static int Main(string[] args)
        {
            var rest = new List<string>();
            foreach (var a in args)
            {
                if (a == "--save") SaveAll = true;
                else if (a == "--long-lines") Source.LineLength = 1000;
                else if (a == "--free") Source.ForceFree = true;
                else rest.Add(a);
            }
            if (rest.Count < 2)
            {
                Console.Error.WriteLine("usage: spfortran OUTPUT-FOLDER FILE.f [FILE2.f ...] [--save] [--long-lines] [--free]");
                return 2;
            }
            string outDir = Path.GetFullPath(rest[0]);
            var files = rest.Skip(1).Select(Path.GetFullPath).ToList();
            foreach (var f in files)
                if (!File.Exists(f)) { Console.Error.WriteLine(f + ": error SF0002: file not found"); return 1; }
            string name = Path.GetFileNameWithoutExtension(files[0]);
            string cls = new string(name.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            if (char.IsDigit(cls[0])) cls = "_" + cls;
            cls += "_Program";
            try
            {
                var p = new Parser();
                foreach (var f in files) p.ParseFile(Source.Read(f));
                string cs = new Emitter(p.Units, cls, p.Types).Emit();
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, name + ".cs"), cs);
                return 0;
            }
            catch (CompileError e)
            {
                Console.Error.WriteLine(e.File + "(" + Math.Max(e.Line, 1) + "): error SF0001: " + e.Message);
                return 1;
            }
        }
    }
}
