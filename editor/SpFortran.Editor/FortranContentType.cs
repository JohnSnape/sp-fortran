// Which files are Fortran, and the names and default looks of the Fortran colors (they appear in
// Tools > Options > Environment > Fonts and Colors, where they can be changed).
using System.ComponentModel.Composition;
using System.Windows.Media;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace SpFortran.Editor
{
    internal static class FortranContentType
    {
        public const string Name = "SPFortran77";

        [Export]
        [Name(Name)]
        [BaseDefinition("code")]
        internal static ContentTypeDefinition Definition = null;

        [Export] [FileExtension(".f")] [ContentType(Name)]
        internal static FileExtensionToContentTypeDefinition F = null;

        [Export] [FileExtension(".for")] [ContentType(Name)]
        internal static FileExtensionToContentTypeDefinition For = null;

        [Export] [FileExtension(".f77")] [ContentType(Name)]
        internal static FileExtensionToContentTypeDefinition F77 = null;
    }

    internal static class FortranClassifications
    {
        public const string Label = "Fortran.Label";
        public const string Continuation = "Fortran.Continuation";
        public const string Sequence = "Fortran.Sequence";
        public const string Intrinsic = "Fortran.Intrinsic";

        [Export] [Name(Label)] [BaseDefinition(PredefinedClassificationTypeNames.Number)]
        internal static ClassificationTypeDefinition LabelType = null;

        [Export] [Name(Continuation)] [BaseDefinition(PredefinedClassificationTypeNames.Operator)]
        internal static ClassificationTypeDefinition ContinuationType = null;

        [Export] [Name(Sequence)] [BaseDefinition(PredefinedClassificationTypeNames.ExcludedCode)]
        internal static ClassificationTypeDefinition SequenceType = null;

        [Export] [Name(Intrinsic)] [BaseDefinition(PredefinedClassificationTypeNames.Identifier)]
        internal static ClassificationTypeDefinition IntrinsicType = null;
    }

    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = FortranClassifications.Label)]
    [Name(FortranClassifications.Label)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class LabelFormat : ClassificationFormatDefinition
    {
        public LabelFormat() { DisplayName = "Fortran Statement Label (columns 1-5)"; IsBold = true; }
    }

    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = FortranClassifications.Continuation)]
    [Name(FortranClassifications.Continuation)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class ContinuationFormat : ClassificationFormatDefinition
    {
        public ContinuationFormat()
        {
            DisplayName = "Fortran Continuation Mark (column 6)";
            IsBold = true;
            ForegroundColor = Color.FromRgb(0xC0, 0x60, 0x20);
        }
    }

    // gray works on both the light and the dark theme
    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = FortranClassifications.Sequence)]
    [Name(FortranClassifications.Sequence)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class SequenceFormat : ClassificationFormatDefinition
    {
        public SequenceFormat()
        {
            DisplayName = "Fortran Card Sequence (columns 73-80, ignored)";
            ForegroundColor = Color.FromRgb(0x80, 0x80, 0x80);
            IsItalic = true;
        }
    }

    [Export(typeof(EditorFormatDefinition))]
    [ClassificationType(ClassificationTypeNames = FortranClassifications.Intrinsic)]
    [Name(FortranClassifications.Intrinsic)]
    [UserVisible(true)]
    [Order(After = Priority.High)]
    internal sealed class IntrinsicFormat : ClassificationFormatDefinition
    {
        public IntrinsicFormat() { DisplayName = "Fortran Intrinsic Function"; IsItalic = true; }
    }
}
