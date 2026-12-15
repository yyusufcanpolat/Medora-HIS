using System.Drawing.Drawing2D;

namespace MEDORA.Desktop.Ui;

/// <summary>Vektör çizgi ikonları (GDI+). Harici görsel dosyası gerekmez; tema rengine uyar ve her ölçekte keskindir.</summary>
public static class Icons
{
    public static void Draw(Graphics g, string name, RectangleF r, Color color, float stroke = 1.6f)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var p = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        PointF P(float fx, float fy) => new(x + fx * w, y + fy * h);
        RectangleF R(float fx, float fy, float fw, float fh) => new(x + fx * w, y + fy * h, fw * w, fh * h);
        switch (name)
        {
            case "home": g.DrawLines(p, new[] { P(.1f, .5f), P(.5f, .12f), P(.9f, .5f) }); g.DrawLines(p, new[] { P(.22f, .42f), P(.22f, .9f), P(.78f, .9f), P(.78f, .42f) }); break;
            case "users": g.DrawEllipse(p, R(.12f, .15f, .34f, .34f)); g.DrawArc(p, R(.02f, .55f, .54f, .6f), 180, 180); g.DrawEllipse(p, R(.56f, .2f, .28f, .28f)); g.DrawArc(p, R(.5f, .58f, .46f, .5f), 200, 140); break;
            case "user": g.DrawEllipse(p, R(.3f, .1f, .4f, .4f)); g.DrawArc(p, R(.12f, .58f, .76f, .7f), 180, 180); break;
            case "calendar": DrawRect(g, p, R(.12f, .2f, .76f, .7f)); g.DrawLine(p, P(.12f, .42f), P(.88f, .42f)); g.DrawLine(p, P(.32f, .1f), P(.32f, .28f)); g.DrawLine(p, P(.68f, .1f), P(.68f, .28f)); break;
            case "stethoscope": g.DrawArc(p, R(.15f, .1f, .4f, .5f), 0, 180); g.DrawLine(p, P(.35f, .6f), P(.35f, .75f)); g.DrawArc(p, R(.35f, .55f, .4f, .38f), 90, 180); g.DrawEllipse(p, R(.68f, .4f, .2f, .2f)); break;
            case "image": DrawRect(g, p, R(.1f, .15f, .8f, .7f)); g.DrawLines(p, new[] { P(.15f, .78f), P(.4f, .5f), P(.58f, .68f), P(.7f, .56f), P(.86f, .74f) }); g.DrawEllipse(p, R(.6f, .25f, .14f, .14f)); break;
            case "flask": g.DrawLines(p, new[] { P(.38f, .1f), P(.38f, .42f), P(.15f, .85f), P(.85f, .85f), P(.62f, .42f), P(.62f, .1f) }); g.DrawLine(p, P(.3f, .1f), P(.7f, .1f)); g.DrawLine(p, P(.25f, .65f), P(.75f, .65f)); break;
            case "bed": g.DrawLine(p, P(.1f, .25f), P(.1f, .85f)); g.DrawLines(p, new[] { P(.1f, .65f), P(.9f, .65f), P(.9f, .85f) }); DrawRect(g, p, R(.42f, .42f, .48f, .23f)); g.DrawEllipse(p, R(.18f, .42f, .16f, .16f)); break;
            case "pill": using (var gp = Capsule(R(.12f, .32f, .76f, .36f))) g.DrawPath(p, gp); g.DrawLine(p, P(.5f, .32f), P(.5f, .68f)); break;
            case "coins": g.DrawEllipse(p, R(.15f, .15f, .5f, .22f)); g.DrawArc(p, R(.15f, .35f, .5f, .22f), 0, 180); g.DrawArc(p, R(.15f, .55f, .5f, .22f), 0, 180); g.DrawLine(p, P(.15f, .26f), P(.15f, .66f)); g.DrawLine(p, P(.65f, .26f), P(.65f, .66f)); g.DrawEllipse(p, R(.55f, .5f, .35f, .35f)); break;
            case "badge": DrawRect(g, p, R(.18f, .12f, .64f, .78f)); g.DrawEllipse(p, R(.36f, .28f, .28f, .26f)); g.DrawLine(p, P(.32f, .7f), P(.68f, .7f)); break;
            case "monitor": DrawRect(g, p, R(.08f, .15f, .84f, .55f)); g.DrawLine(p, P(.5f, .7f), P(.5f, .85f)); g.DrawLine(p, P(.3f, .87f), P(.7f, .87f)); break;
            case "wrench": g.DrawLine(p, P(.2f, .82f), P(.58f, .44f)); g.DrawArc(p, R(.48f, .12f, .4f, .4f), 120, 270); break;
            case "building": DrawRect(g, p, R(.2f, .12f, .6f, .78f)); for (var i = 0; i < 3; i++) { g.DrawLine(p, P(.35f, .28f + i * .16f), P(.42f, .28f + i * .16f)); g.DrawLine(p, P(.58f, .28f + i * .16f), P(.65f, .28f + i * .16f)); } g.DrawRectangle(p, x + .43f * w, y + .72f * h, .14f * w, .18f * h); break;
            case "globe": g.DrawEllipse(p, R(.1f, .1f, .8f, .8f)); g.DrawEllipse(p, R(.32f, .1f, .36f, .8f)); g.DrawLine(p, P(.1f, .5f), P(.9f, .5f)); break;
            case "chart": g.DrawLine(p, P(.12f, .88f), P(.88f, .88f)); g.DrawLine(p, P(.25f, .88f), P(.25f, .55f)); g.DrawLine(p, P(.45f, .88f), P(.45f, .3f)); g.DrawLine(p, P(.65f, .88f), P(.65f, .45f)); g.DrawLine(p, P(.85f, .88f), P(.85f, .15f)); break;
            case "gear": g.DrawEllipse(p, R(.32f, .32f, .36f, .36f)); for (var i = 0; i < 8; i++) { var a = i * Math.PI / 4; g.DrawLine(p, P(.5f + .28f * (float)Math.Cos(a), .5f + .28f * (float)Math.Sin(a)), P(.5f + .42f * (float)Math.Cos(a), .5f + .42f * (float)Math.Sin(a))); } break;
            case "search": g.DrawEllipse(p, R(.12f, .12f, .5f, .5f)); g.DrawLine(p, P(.55f, .55f), P(.88f, .88f)); break;
            case "bell": g.DrawArc(p, R(.22f, .15f, .56f, .6f), 180, 180); g.DrawLines(p, new[] { P(.22f, .45f), P(.22f, .7f), P(.12f, .8f), P(.88f, .8f), P(.78f, .7f), P(.78f, .45f) }); g.DrawArc(p, R(.4f, .78f, .2f, .14f), 0, 180); break;
            case "chat": DrawRect(g, p, R(.1f, .15f, .8f, .55f)); g.DrawLines(p, new[] { P(.3f, .7f), P(.25f, .88f), P(.48f, .7f) }); break;
            case "logout": g.DrawLines(p, new[] { P(.55f, .15f), P(.15f, .15f), P(.15f, .85f), P(.55f, .85f) }); g.DrawLine(p, P(.4f, .5f), P(.9f, .5f)); g.DrawLines(p, new[] { P(.75f, .35f), P(.9f, .5f), P(.75f, .65f) }); break;
            case "plus": g.DrawLine(p, P(.5f, .15f), P(.5f, .85f)); g.DrawLine(p, P(.15f, .5f), P(.85f, .5f)); break;
            case "close": g.DrawLine(p, P(.25f, .25f), P(.75f, .75f)); g.DrawLine(p, P(.75f, .25f), P(.25f, .75f)); break;
            case "refresh": g.DrawArc(p, R(.15f, .15f, .7f, .7f), -60, 300); g.DrawLines(p, new[] { P(.62f, .12f), P(.8f, .2f), P(.72f, .38f) }); break;
            case "excel": DrawRect(g, p, R(.15f, .1f, .7f, .8f)); g.DrawLine(p, P(.32f, .32f), P(.68f, .68f)); g.DrawLine(p, P(.68f, .32f), P(.32f, .68f)); break;
            case "menu": for (var i = 0; i < 3; i++) g.DrawLine(p, P(.15f, .28f + i * .22f), P(.85f, .28f + i * .22f)); break;
            case "moon": g.DrawArc(p, R(.15f, .15f, .7f, .7f), 60, 270); g.DrawArc(p, R(.38f, .05f, .55f, .55f), 110, 150); break;
            case "sun": g.DrawEllipse(p, R(.32f, .32f, .36f, .36f)); for (var i = 0; i < 8; i++) { var a = i * Math.PI / 4; g.DrawLine(p, P(.5f + .3f * (float)Math.Cos(a), .5f + .3f * (float)Math.Sin(a)), P(.5f + .42f * (float)Math.Cos(a), .5f + .42f * (float)Math.Sin(a))); } break;
            case "heart": using (var gp = Heart(r)) g.DrawPath(p, gp); break;
            case "shield": g.DrawLines(p, new[] { P(.5f, .08f), P(.85f, .2f), P(.8f, .6f), P(.5f, .92f), P(.2f, .6f), P(.15f, .2f), P(.5f, .08f) }); break;
            case "ticket": DrawRect(g, p, R(.1f, .25f, .8f, .5f)); g.DrawLine(p, P(.62f, .25f), P(.62f, .75f)); break;
            case "box": g.DrawLines(p, new[] { P(.1f, .3f), P(.5f, .12f), P(.9f, .3f), P(.9f, .75f), P(.5f, .92f), P(.1f, .75f), P(.1f, .3f), P(.5f, .48f), P(.9f, .3f) }); g.DrawLine(p, P(.5f, .48f), P(.5f, .92f)); break;
            case "cart": g.DrawLines(p, new[] { P(.08f, .18f), P(.22f, .18f), P(.32f, .68f), P(.82f, .68f), P(.9f, .32f), P(.26f, .32f) }); g.DrawEllipse(p, R(.32f, .76f, .12f, .12f)); g.DrawEllipse(p, R(.7f, .76f, .12f, .12f)); break;
            case "alert": g.DrawLines(p, new[] { P(.5f, .1f), P(.92f, .88f), P(.08f, .88f), P(.5f, .1f) }); g.DrawLine(p, P(.5f, .38f), P(.5f, .62f)); g.DrawLine(p, P(.5f, .74f), P(.5f, .75f)); break;
            case "scalpel": g.DrawLine(p, P(.15f, .85f), P(.55f, .45f)); g.DrawLines(p, new[] { P(.55f, .45f), P(.88f, .12f), P(.7f, .55f), P(.55f, .45f) }); break;
            case "activity": g.DrawLines(p, new[] { P(.05f, .55f), P(.3f, .55f), P(.42f, .2f), P(.58f, .85f), P(.7f, .55f), P(.95f, .55f) }); break;
            case "history": g.DrawArc(p, R(.12f, .12f, .76f, .76f), 200, 300); g.DrawLines(p, new[] { P(.5f, .3f), P(.5f, .52f), P(.66f, .62f) }); g.DrawLines(p, new[] { P(.1f, .3f), P(.18f, .46f), P(.32f, .38f) }); break;
            case "file": g.DrawLines(p, new[] { P(.2f, .08f), P(.6f, .08f), P(.82f, .3f), P(.82f, .92f), P(.2f, .92f), P(.2f, .08f) }); g.DrawLines(p, new[] { P(.6f, .08f), P(.6f, .3f), P(.82f, .3f) }); break;
            case "list": for (var i = 0; i < 3; i++) { g.DrawLine(p, P(.32f, .25f + i * .25f), P(.88f, .25f + i * .25f)); g.DrawEllipse(p, R(.1f, .21f + i * .25f, .08f, .08f)); } break;
            case "scale": g.DrawLine(p, P(.5f, .1f), P(.5f, .88f)); g.DrawLine(p, P(.15f, .25f), P(.85f, .25f)); g.DrawArc(p, R(.05f, .35f, .3f, .25f), 0, 180); g.DrawArc(p, R(.65f, .35f, .3f, .25f), 0, 180); g.DrawLine(p, P(.3f, .88f), P(.7f, .88f)); break;
            case "sparkle": g.DrawLine(p, P(.5f, .1f), P(.5f, .9f)); g.DrawLine(p, P(.1f, .5f), P(.9f, .5f)); g.DrawLine(p, P(.25f, .25f), P(.75f, .75f)); g.DrawLine(p, P(.75f, .25f), P(.25f, .75f)); break;
            case "food": g.DrawEllipse(p, R(.15f, .15f, .7f, .7f)); g.DrawEllipse(p, R(.32f, .32f, .36f, .36f)); break;
            case "check": g.DrawLines(p, new[] { P(.15f, .52f), P(.4f, .75f), P(.85f, .25f) }); break;
            case "flag": g.DrawLine(p, P(.2f, .1f), P(.2f, .92f)); g.DrawLines(p, new[] { P(.2f, .15f), P(.82f, .15f), P(.68f, .35f), P(.82f, .55f), P(.2f, .55f) }); break;
            case "arrow": g.DrawLine(p, P(.15f, .5f), P(.85f, .5f)); g.DrawLines(p, new[] { P(.6f, .25f), P(.85f, .5f), P(.6f, .75f) }); break;
            case "chevronLeft": g.DrawLines(p, new[] { P(.62f, .2f), P(.35f, .5f), P(.62f, .8f) }); break;
            case "chevron": g.DrawLines(p, new[] { P(.35f, .2f), P(.65f, .5f), P(.35f, .8f) }); break;
            case "chevronDown": g.DrawLines(p, new[] { P(.2f, .38f), P(.5f, .66f), P(.8f, .38f) }); break;
            case "key": g.DrawEllipse(p, R(.1f, .3f, .36f, .36f)); g.DrawLine(p, P(.46f, .48f), P(.9f, .48f)); g.DrawLine(p, P(.78f, .48f), P(.78f, .66f)); g.DrawLine(p, P(.66f, .48f), P(.66f, .6f)); break;
            default: g.DrawEllipse(p, R(.25f, .25f, .5f, .5f)); break;
        }
    }

    private static void DrawRect(Graphics g, Pen p, RectangleF r) { using var gp = Rounded(r, Math.Min(r.Width, r.Height) * .15f); g.DrawPath(p, gp); }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var gp = new GraphicsPath();
        var d = Math.Max(1f, radius * 2);
        gp.AddArc(r.X, r.Y, d, d, 180, 90);
        gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        gp.CloseFigure();
        return gp;
    }

    private static GraphicsPath Capsule(RectangleF r) => Rounded(r, r.Height / 2);

    private static GraphicsPath Heart(RectangleF r)
    {
        var gp = new GraphicsPath();
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        gp.AddBezier(x + w * .5f, y + h * .88f, x + w * .05f, y + h * .55f, x + w * .1f, y + h * .1f, x + w * .5f, y + h * .32f);
        gp.AddBezier(x + w * .5f, y + h * .32f, x + w * .9f, y + h * .1f, x + w * .95f, y + h * .55f, x + w * .5f, y + h * .88f);
        return gp;
    }

    /// <summary>MEDORA logosu: lacivert zemin üzerinde şampanya altını çizgili artı işareti (web logosuyla aynı).</summary>
    public static void Logo(Graphics g, RectangleF r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = Rounded(r, r.Width * .22f)) using (var b = new SolidBrush(Theme.Navy)) g.FillPath(b, bg);
        using (var frame = Rounded(new RectangleF(r.X + r.Width * .07f, r.Y + r.Height * .07f, r.Width * .86f, r.Height * .86f), r.Width * .17f))
        using (var p = new Pen(Color.FromArgb(140, Theme.Gold), Math.Max(1f, r.Width / 42f))) g.DrawPath(p, frame);
        float u = r.Width / 64f, x = r.X, y = r.Y;
        var cross = new[] { new PointF(27, 15), new PointF(37, 15), new PointF(37, 27), new PointF(49, 27), new PointF(49, 37), new PointF(37, 37), new PointF(37, 49), new PointF(27, 49), new PointF(27, 37), new PointF(15, 37), new PointF(15, 27), new PointF(27, 27) }
            .Select(pt => new PointF(x + pt.X * u, y + pt.Y * u)).ToArray();
        using (var p = new Pen(Theme.GoldLight, Math.Max(1.2f, 2.6f * u)) { LineJoin = LineJoin.Round }) g.DrawPolygon(p, cross);
        using (var b2 = new SolidBrush(Theme.Gold)) g.FillEllipse(b2, x + 28.8f * u, y + 28.8f * u, 6.4f * u, 6.4f * u);
    }

    public static Bitmap Bitmap(string name, int size, Color color)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        Draw(g, name, new RectangleF(1, 1, size - 2, size - 2), color, Math.Max(1.2f, size / 12f));
        return bmp;
    }
}
