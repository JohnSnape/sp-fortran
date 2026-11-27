// MSBuild task: Fortran 77 -> C# with spfortran.
// All the Fortran files of the project are one program, compiled together into one C# file.
// The compiler's messages ("file(line): error SF0001: ...") become Visual Studio errors you can
// double-click, with a plain-English hint for the mistakes made most often.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

public class FortranCompile : Task
{
    [Required] public ITaskItem[] Sources { get; set; }
    public ITaskItem[] Includes { get; set; }
    [Required] public string Compiler { get; set; }
    [Required] public string OutputDir { get; set; }
    [Required] public string ProjectDir { get; set; }
    public bool Save { get; set; }
    public bool LongLines { get; set; }

    [Output] public ITaskItem[] Generated { get; set; }
    [Output] public string MainClass { get; set; }

    static readonly Regex Diag = new Regex(@"^(?<file>.+?)\((?<line>\d+)\): (?<kind>error|warning) (?<code>SF\d+): (?<msg>.*)$");
    static readonly Regex ClassName = new Regex(@"public static partial class (?<c>\w+_Program)\b");

    // message (start) -> hint
    static readonly (string, string)[] Hints =
    {
        ("can't understand this statement", "Fortran 77 is fixed form: a statement starts in column 7 (columns 1-5 are the label, column 6 marks a continuation line) and ends at column 72."),
        ("missing END", "Every main program, SUBROUTINE and FUNCTION ends with an END statement."),
        ("isn't in the files being compiled", "Add the file with that subroutine or function to the project, or check the spelling."),
        ("has no type (IMPLICIT NONE)", "With IMPLICIT NONE every variable must be declared (INTEGER, REAL, ...)."),
        ("expected", "Check this statement for a missing comma or parenthesis; anything after column 72 is ignored."),
    };

    public override bool Execute()
    {
        Directory.CreateDirectory(OutputDir);
        if (!File.Exists(Compiler))
        {
            Log.LogError(null, "SF0004", null, null, 0, 0, 0, 0,
                "The Fortran compiler wasn't found at {0}. Reinstall SpFortran.Sdk.", Compiler);
            return false;
        }
        var files = Sources.Select(s => Path.GetFullPath(Path.Combine(ProjectDir, s.ItemSpec)))
                           .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Program.f first (the generated class is named after the first file), then the rest in name order
        files = files.OrderBy(f => Path.GetFileNameWithoutExtension(f).Equals("Program", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                     .ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        string name = Path.GetFileNameWithoutExtension(files[0]);
        string cs = Path.Combine(OutputDir, name + ".cs");
        string stamp = Path.Combine(OutputDir, "inputs.txt");
        string inputs = string.Join("\n", files) + "\n" + Save + LongLines;

        // up to date: the C# is newer than every source, INCLUDE file and the compiler, same inputs
        var deps = files.Concat((Includes ?? Array.Empty<ITaskItem>()).Select(i => Path.GetFullPath(Path.Combine(ProjectDir, i.ItemSpec)))).ToList();
        deps.Add(Compiler);
        bool upToDate = File.Exists(cs) && File.Exists(stamp) && File.ReadAllText(stamp) == inputs
            && deps.All(d => !File.Exists(d) || File.GetLastWriteTimeUtc(d) <= File.GetLastWriteTimeUtc(cs));
        if (!upToDate)
        {
            foreach (var old in Directory.GetFiles(OutputDir, "*.cs")) File.Delete(old);
            if (!Run(files)) return false;
            File.WriteAllText(stamp, inputs);
        }
        if (!File.Exists(cs))
        {
            Log.LogError(null, "SF0005", null, null, 0, 0, 0, 0, "The Fortran compiler produced no output.");
            return false;
        }
        Generated = new ITaskItem[] { new TaskItem(cs) };
        var m = ClassName.Match(File.ReadAllText(cs));
        MainClass = m.Success ? "SpFortranPrograms." + m.Groups["c"].Value : null;
        return !Log.HasLoggedErrors;
    }

    bool Run(List<string> files)
    {
        var args = new StringBuilder();
        args.Append('"').Append(OutputDir.TrimEnd('\\')).Append('"');
        foreach (var f in files) args.Append(" \"").Append(f).Append('"');
        if (Save) args.Append(" --save");
        if (LongLines) args.Append(" --long-lines");
        var psi = new ProcessStartInfo(Compiler, args.ToString())
        {
            WorkingDirectory = ProjectDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        var output = new List<string>();
        using (var p = Process.Start(psi))
        {
            p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.WaitForExit();
            p.WaitForExit();
            foreach (var line in output)
            {
                var m = Diag.Match(line);
                if (!m.Success) { if (line.Trim().Length > 0) Log.LogMessage(MessageImportance.High, line); continue; }
                string msg = m.Groups["msg"].Value;
                foreach (var (start, hint) in Hints)
                    if (msg.Contains(start)) { msg += " -- " + hint; break; }
                int ln = int.Parse(m.Groups["line"].Value);
                if (m.Groups["kind"].Value == "error")
                    Log.LogError(null, m.Groups["code"].Value, null, m.Groups["file"].Value, ln, 0, 0, 0, msg);
                else
                    Log.LogWarning(null, m.Groups["code"].Value, null, m.Groups["file"].Value, ln, 0, 0, 0, msg);
            }
            if (p.ExitCode != 0 && !Log.HasLoggedErrors)
                Log.LogError(null, "SF0006", null, null, 0, 0, 0, 0, "The Fortran compiler stopped with exit code {0}.", p.ExitCode);
            return p.ExitCode == 0;
        }
    }
}
