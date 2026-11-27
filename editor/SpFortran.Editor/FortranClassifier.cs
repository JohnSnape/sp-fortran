// Syntax colors: each line goes through Core.FortranScanner.
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using SpFortran.Editor.Core;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace SpFortran.Editor
{
    [Export(typeof(IClassifierProvider))]
    [ContentType(FortranContentType.Name)]
    internal sealed class FortranClassifierProvider : IClassifierProvider
    {
        [Import] internal IClassificationTypeRegistryService Registry = null;
        [Import] internal IStandardClassificationService Standard = null;

        public IClassifier GetClassifier(ITextBuffer buffer)
            => buffer.Properties.GetOrCreateSingletonProperty(() => new FortranClassifier(Registry, Standard));
    }

    internal sealed class FortranClassifier : IClassifier
    {
        readonly IClassificationType[] types;

        public FortranClassifier(IClassificationTypeRegistryService registry, IStandardClassificationService std)
        {
            types = new IClassificationType[Enum.GetValues(typeof(TokenKind)).Length];
            types[(int)TokenKind.Label] = registry.GetClassificationType(FortranClassifications.Label);
            types[(int)TokenKind.Continuation] = registry.GetClassificationType(FortranClassifications.Continuation);
            types[(int)TokenKind.Sequence] = registry.GetClassificationType(FortranClassifications.Sequence);
            types[(int)TokenKind.Intrinsic] = registry.GetClassificationType(FortranClassifications.Intrinsic);
            types[(int)TokenKind.Comment] = std.Comment;
            types[(int)TokenKind.Keyword] = std.Keyword;
            types[(int)TokenKind.String] = std.StringLiteral;
            types[(int)TokenKind.Number] = std.NumberLiteral;
            types[(int)TokenKind.Operator] = std.Operator;
            types[(int)TokenKind.Identifier] = std.Identifier;
        }

#pragma warning disable CS0067 // each line's colors depend on that line only, so nothing else changes
        public event EventHandler<ClassificationChangedEventArgs> ClassificationChanged;
#pragma warning restore CS0067

        public IList<ClassificationSpan> GetClassificationSpans(SnapshotSpan span)
        {
            var result = new List<ClassificationSpan>();
            var snapshot = span.Snapshot;
            int first = snapshot.GetLineNumberFromPosition(span.Start);
            int last = snapshot.GetLineNumberFromPosition(span.End);
            for (int n = first; n <= last; n++)
            {
                var line = snapshot.GetLineFromLineNumber(n);
                if (line.Length == 0) continue;
                foreach (var t in FortranScanner.ScanLine(line.GetText()))
                {
                    var s = new SnapshotSpan(snapshot, line.Start + t.Start, t.Length);
                    if (s.IntersectsWith(span)) result.Add(new ClassificationSpan(s, types[(int)t.Kind]));
                }
            }
            return result;
        }
    }
}
