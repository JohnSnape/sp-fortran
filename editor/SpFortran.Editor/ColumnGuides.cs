// The card layout drawn behind the text: a light band over the label field (columns 1-5) and the
// sequence area (73+), a dotted line before the continuation column (6), a line where statements
// start (column 7), and a firmer line after column 72, where statements must end.
using System.ComponentModel.Composition;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SpFortran.Editor.Core;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace SpFortran.Editor
{
    [Export(typeof(IWpfTextViewCreationListener))]
    [ContentType(FortranContentType.Name)]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class ColumnGuidesFactory : IWpfTextViewCreationListener
    {
        public const string LayerName = "FortranColumnGuides";

        [Export(typeof(AdornmentLayerDefinition))]
        [Name(LayerName)]
        [Order(After = PredefinedAdornmentLayers.Selection, Before = PredefinedAdornmentLayers.Text)]
        internal AdornmentLayerDefinition Layer = null;

        public void TextViewCreated(IWpfTextView view) => new ColumnGuides(view);
    }

    internal sealed class ColumnGuides
    {
        readonly IWpfTextView view;
        readonly IAdornmentLayer layer;

        static readonly Brush Band = Frozen(new SolidColorBrush(Color.FromArgb(0x1C, 0x80, 0x80, 0x80)));
        static readonly Brush Guide = Frozen(new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)));
        static readonly Brush Edge = Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0xC0, 0x60, 0x60)));

        static Brush Frozen(Brush b) { b.Freeze(); return b; }

        public ColumnGuides(IWpfTextView view)
        {
            this.view = view;
            layer = view.GetAdornmentLayer(ColumnGuidesFactory.LayerName);
            view.LayoutChanged += (s, e) => Draw();
            view.ViewportWidthChanged += (s, e) => Draw();
            view.ViewportHeightChanged += (s, e) => Draw();
        }

        void Draw()
        {
            layer.RemoveAllAdornments();
            if (view.IsClosed) return;
            double w = view.FormattedLineSource.ColumnWidth;
            double left = view.TextViewLines.Count > 0 ? view.TextViewLines.FirstVisibleLine.TextLeft : 0;
            double top = view.ViewportTop, height = view.ViewportHeight, right = view.ViewportRight;
            double X(int column0) => left + column0 * w;

            AddRect(X(0), X(5), top, height);                                   // label field
            AddRect(X(FortranScanner.CodeEnd), right, top, height);              // sequence area
            AddLine(X(5), top, height, Guide, new DoubleCollection { 2, 3 });    // continuation column
            AddLine(X(FortranScanner.CodeStart), top, height, Guide, null);      // statements start, column 7
            AddLine(X(FortranScanner.CodeEnd), top, height, Edge, null);         // after column 72
        }

        void AddRect(double x1, double x2, double top, double height)
        {
            if (x2 <= x1) return;
            var r = new Rectangle { Width = x2 - x1, Height = height, Fill = Band, IsHitTestVisible = false };
            Canvas.SetLeft(r, x1);
            Canvas.SetTop(r, top);
            layer.AddAdornment(AdornmentPositioningBehavior.ViewportRelative, null, null, r, null);
        }

        void AddLine(double x, double top, double height, Brush brush, DoubleCollection dashes)
        {
            x = System.Math.Floor(x) + 0.5;   // a crisp one-pixel line
            var l = new Line
            {
                X1 = x, X2 = x, Y1 = top, Y2 = top + height,
                Stroke = brush, StrokeThickness = 1, IsHitTestVisible = false, SnapsToDevicePixels = true,
            };
            if (dashes != null) l.StrokeDashArray = dashes;
            layer.AddAdornment(AdornmentPositioningBehavior.ViewportRelative, null, null, l, null);
        }
    }
}
