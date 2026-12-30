using System.Windows;
using System.Windows.Media;

namespace ScreenshotBox;

/// <summary>Eigene Symbole der Leiste (24×24-Raster), angelehnt an die Bedeutung der Original-Knöpfe.</summary>
internal static class Icons
{
    public enum Kind { Close, Screen, Window, Selection, RecordScreen, RecordSelection, Chevron, Pen, Highlighter, Shape, Text, Crop, Rotate, Undo, Trash, Copy, Done, Arrow, Rect, Ellipse, Line, Stop, Play, Pause }

    public static DrawingImage Get(Kind kind, Brush brush, double stroke = 1.6)
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            // Transparenter Rahmen sorgt für ein festes 24×24-Raster.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            var pen = new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var dashed = new Pen(brush, stroke) { DashStyle = new DashStyle([1.6, 1.4], 0), DashCap = PenLineCap.Flat };
            switch (kind)
            {
                case Kind.Close:
                    dc.DrawEllipse(brush, null, new Point(12, 12), 8.5, 8.5);
                    var x = new Pen(Theme.Dark ? Brushes.Black : Brushes.White, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    dc.DrawLine(x, new Point(9, 9), new Point(15, 15));
                    dc.DrawLine(x, new Point(15, 9), new Point(9, 15));
                    break;
                case Kind.Screen:
                    dc.DrawRoundedRectangle(null, pen, new Rect(3, 5, 18, 14), 2, 2);
                    dc.DrawRoundedRectangle(brush, null, new Rect(5.5, 7.5, 13, 9), 0.8, 0.8);
                    break;
                case Kind.Window:
                    dc.DrawRoundedRectangle(null, pen, new Rect(3, 5, 18, 14), 2, 2);
                    dc.DrawRoundedRectangle(brush, null, new Rect(6, 8.5, 12, 8), 1, 1);
                    break;
                case Kind.Selection:
                    dc.DrawRoundedRectangle(null, pen, new Rect(3, 5, 18, 14), 2, 2);
                    dc.DrawRectangle(null, dashed, new Rect(6.5, 8.5, 11, 7));
                    break;
                case Kind.RecordScreen:
                    dc.DrawRoundedRectangle(null, pen, new Rect(3, 5, 18, 14), 2, 2);
                    dc.DrawRoundedRectangle(brush, null, new Rect(5.5, 7.5, 13, 9), 0.8, 0.8);
                    RecordDot(dc, brush);
                    break;
                case Kind.RecordSelection:
                    dc.DrawRoundedRectangle(null, pen, new Rect(3, 5, 18, 14), 2, 2);
                    dc.DrawRectangle(null, dashed, new Rect(6, 8, 9, 6));
                    RecordDot(dc, brush);
                    break;
                case Kind.Chevron:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M8,10 L12,14 L16,10"));
                    break;
                case Kind.Pen:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M5,19 L6,15 L16,5 L19,8 L9,18 Z M14,7 L17,10"));
                    break;
                case Kind.Highlighter:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M7,15 L15,5 L19,9 L11,17 Z M7,15 L5,19 L9,19 L11,17"));
                    break;
                case Kind.Shape:
                    dc.DrawRectangle(null, pen, new Rect(4, 9, 10, 10));
                    dc.DrawEllipse(null, pen, new Point(15, 9), 5, 5);
                    break;
                case Kind.Rect:
                    dc.DrawRectangle(null, pen, new Rect(4, 6, 16, 12));
                    break;
                case Kind.Ellipse:
                    dc.DrawEllipse(null, pen, new Point(12, 12), 8, 6);
                    break;
                case Kind.Line:
                    dc.DrawLine(pen, new Point(5, 19), new Point(19, 5));
                    break;
                case Kind.Arrow:
                    dc.DrawLine(pen, new Point(5, 19), new Point(18, 6));
                    dc.DrawGeometry(null, pen, Geometry.Parse("M11,6 L18,6 L18,13"));
                    break;
                case Kind.Text:
                    dc.DrawGeometry(null, new Pen(brush, stroke + 0.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                        Geometry.Parse("M6,7 L6,5 L18,5 L18,7 M12,5 L12,19 M9,19 L15,19"));
                    break;
                case Kind.Crop:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M7,3 L7,17 L21,17 M3,7 L17,7 L17,21"));
                    break;
                case Kind.Rotate:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M6,12 A6,6 0 1 0 9,6.8 M9,3 L9,7 L5,7"));
                    break;
                case Kind.Undo:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M9,6 L5,10 L9,14 M5,10 L14,10 A5,5 0 0 1 14,20 L10,20"));
                    break;
                case Kind.Trash:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M5,7 L19,7 M10,7 L10,4.5 L14,4.5 L14,7 M7,7 L8,20 L16,20 L17,7 M10.5,10.5 L10.5,16.5 M13.5,10.5 L13.5,16.5"));
                    break;
                case Kind.Copy:
                    dc.DrawRoundedRectangle(null, pen, new Rect(8, 8, 11, 12), 2, 2);
                    dc.DrawGeometry(null, pen, Geometry.Parse("M5,15 L5,6 A2,2 0 0 1 7,4 L15,4"));
                    break;
                case Kind.Done:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M5,12.5 L10,17 L19,7"));
                    break;
                case Kind.Stop:
                    dc.DrawRoundedRectangle(brush, null, new Rect(7, 7, 10, 10), 2, 2);
                    break;
                case Kind.Play:
                    dc.DrawGeometry(brush, null, Geometry.Parse("M8,5 L19,12 L8,19 Z"));
                    break;
                case Kind.Pause:
                    dc.DrawRoundedRectangle(brush, null, new Rect(7, 5, 3.5, 14), 1, 1);
                    dc.DrawRoundedRectangle(brush, null, new Rect(13.5, 5, 3.5, 14), 1, 1);
                    break;
            }
        }
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return img;
    }

    private static void RecordDot(DrawingContext dc, Brush brush)
    {
        // Ausgestanzter Kreis unten rechts mit Punkt – Zeichen für Video.
        dc.DrawEllipse(Theme.BarBackground, null, new Point(19, 18), 5.2, 5.2);
        dc.DrawEllipse(null, new Pen(brush, 1.4), new Point(19, 18), 3.8, 3.8);
        dc.DrawEllipse(brush, null, new Point(19, 18), 1.9, 1.9);
    }
}
