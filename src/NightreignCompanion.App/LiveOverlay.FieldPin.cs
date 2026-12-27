using System.Windows;
using System.Windows.Media;

namespace NightreignCompanion.App;

internal sealed partial class LiveOverlay
{
    internal sealed partial class LiveOverlayDrawing
    {
        private void DrawFieldPin(DrawingContext dc, FieldPin? pin, GameOverlayCard? note)
        {
            // A text-only reminder stays under the compass. It never gets an
            // arrow, cached direction or guessed location from the last map.
            var lines = note != null && note.Detail.Length > 21 ? 2 : 1;
            var bounds = GameOverlayPresentation.FieldBounds(ActualWidth, ActualHeight, _scale, lines);
            double scale = bounds.Width / 334;
            if (scale <= 0) return;
            var mid = ActualWidth * .5;
            var y = ActualHeight * .126;
            // Keep the centre diamond and the game's original tick marks visible.
            if (note == null && pin?.Turn is { } turn)
            {
                var x = mid + Math.Clamp(turn, -82, 82) / 90 * HudCompass.Pitch * ActualWidth / 2560;
                var tip = new Point(x, y + 5 * scale);
                var edge = Math.Abs(turn) > 82;
                var toward = edge ? new Vector(Math.Sign(turn), 0) : new Vector(0, -1);
                var offset = new Vector(-toward.Y, toward.X);
                var foot = tip - toward * 10 * scale;
                foreach (var side in new[] { -1, 1 })
                {
                    var end = foot + offset * (side * 7 * scale);
                    dc.DrawLine(new Pen(Ink, 6 * scale), tip, end);
                    dc.DrawLine(new Pen(Lead, 3 * scale), tip, end);
                }
            }
            dc.PushTransform(new TranslateTransform(bounds.X, bounds.Y));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.PushOpacity(_opacity);
            dc.DrawRoundedRectangle(Ink, new Pen(Palette.Brush("#756F654F"), .8), new(0, 0, 334, bounds.Height / scale), 7, 7);
            dc.DrawRectangle(Lead, null, new(0, 11, 2, bounds.Height / scale - 22));
            dc.Pop();
            if (note != null)
            {
                double labelWidth = Math.Min(131, note.Title.Length * 12 + 2);
                CardText(dc, note.Body, 14, 6, 17, 299 - labelWidth, 1, Lead);
                CardText(dc, note.Title, 321 - labelWidth, 10, 12, labelWidth, 1, Quiet);
                CardText(dc, note.Detail, 14, 35, 14, 307, lines, Palette.Text);
            }
            else if (pin is { AtSite: true })
            {
                CardText(dc, pin.Name + "   " + pin.Action, 14, 7, 17, 307, 1, Lead);
                CardText(dc, pin.Source, 14, 35, 14, 307, 1, Palette.Text);
            }
            else if (pin != null)
            {
                CardText(dc, pin.Cue + "   " + pin.Name, 14, 6, 18, 230, 1, Lead);
                CardText(dc, pin.Source, 255, 10, 13, 72, 1, Quiet);
                CardText(dc, (pin.Turn == null ? "" : pin.Bearing + "   ·   ") + pin.Action, 14, 35, 14, 307, 1, Palette.Text);
            }
            dc.Pop(); dc.Pop();
        }
    }
}
