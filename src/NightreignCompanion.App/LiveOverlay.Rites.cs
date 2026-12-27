using System.Windows;
using System.Windows.Media;

namespace NightreignCompanion.App;

internal sealed partial class LiveOverlay
{
    internal sealed partial class LiveOverlayDrawing
    {
        private static readonly Brush RiteBackground = Palette.Brush("#0B1019");
        private static readonly Brush RiteLine = Palette.Brush("#353D48");
        private static readonly Brush Attention = Palette.Brush("#FFB095");
        private static readonly Brush Celadon = Palette.Brush("#98E5CD");
        private static readonly Brush ActiveSlot = Palette.Brush("#242E40");

        private void DrawRite(DrawingContext dc, GameOverlayCard card, RiteHint hint)
        {
            var r = GameOverlayPresentation.RiteBounds(ActualWidth, ActualHeight, _scale, card);
            if (r.IsEmpty || r.Width < 110 || r.Height < 17) return;
            var accent = hint.Tone switch
            {
                RiteTone.Caution => Attention, RiteTone.Change => Celadon, RiteTone.Keep => Lead, _ => Trail
            };
            dc.PushClip(new RectangleGeometry(r));
            dc.PushOpacity(_opacity);
            dc.DrawRoundedRectangle(RiteBackground, null, r, 6, 6);
            if (hint.Area == RiteArea.Inline)
            {
                var one = r.Height < 38;
                var fs = Math.Min(ActualHeight * .017 * _scale, r.Height / (one ? 1.65 : 3.35));
                CardText(dc, one ? hint.Action + "  " + hint.Reason : hint.Action,
                    r.X + fs * .55, r.Y + fs * .11, fs, r.Width - fs, 1, accent);
                if (!one) CardText(dc, hint.Reason.Length > 0 ? hint.Reason : hint.Next,
                    r.X + fs * .55, r.Y + fs * 1.73, fs * .93, r.Width - fs, 1, Palette.Text);
            }
            else
            {
                var s = r.Width / 550;
                Point At(double x, double y) => new(r.X + x*s, r.Y + y*s);
                void Label(string value, double x, double y, double font, double width, Brush brush, int lines = 1)
                {
                    if (value.Length > 0) CardText(dc, value, r.X+x*s, r.Y+y*s, font*s, width*s, lines, brush);
                }
                dc.DrawRoundedRectangle(accent,null,new Rect(At(0,15), At(3.5,47)),s,s);
                Label(hint.Action, 19, 9, 26, 510, accent);
                Label(hint.Reason, 20, 51, 18, 511, Palette.Text, 2);
                Label(hint.Next, 20, 99, 16, 511, Trail);
                if (hint.Cells.Length > 0) dc.DrawLine(new Pen(RiteLine, s), At(19,126), At(531,126));
                foreach (var cell in hint.Cells)
                {
                    double x = 19 + (cell.Number - 1) * 174;
                    var pigment = cell.Color switch
                    {
                        "红" => Attention, "蓝" => Trail, "黄" => Lead, "绿" => Celadon, _ => Quiet
                    };
                    if (cell.Focus) dc.DrawRoundedRectangle(ActiveSlot,null,new Rect(At(x-5,130),At(x+162,164)),4*s,4*s);
                    dc.DrawEllipse(cell.Inspected ? pigment : null, new Pen(pigment,1.3*s), At(x+13,147),11*s,11*s);
                    Label(cell.Number.ToString(), x+8.4, 135.2, 15, 18, cell.Inspected ? Ink : pigment);
                    Label(cell.Label, x+33, 135, 16, 127, cell.Focus ? Brushes.White : Quiet);
                }
            }
            dc.Pop();
            dc.Pop();
        }
    }
}
