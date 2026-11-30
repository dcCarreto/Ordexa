#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false
// Exports the brand images from their SVG sources: src/Ordexa.App/Ordexa.ico and the installer's wizard bitmaps.
// Usage (from the repo root): dotnet run installer/make-brand.cs
// Renders only the SVG subset the brand files use: rect, g (fill, opacity, translate/scale), linearGradient.
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

static class Program
{
    static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    [STAThread]
    static void Main()
    {
        var brand = Path.GetFullPath("src/Ordexa.App/Assets/Brand");
        var installer = Path.GetFullPath("installer/Assets");

        // Each icon size comes from the drawing made for it: the same symbol, pixel-fitted at small sizes.
        (int Size, string Source)[] frames = [(16, "16"), (20, "20"), (24, "24"), (32, "32"), (40, "48"), (48, "48"), (64, "256"), (256, "256")];
        var pngs = frames.Select(f => Png(Render(Path.Combine(brand, $"ordexa-symbol-{f.Source}.svg"), f.Size, f.Size))).ToList();
        WriteIco(Path.GetFullPath("src/Ordexa.App/Ordexa.ico"), frames.Select(f => f.Size).ToArray(), pngs);

        foreach (var (name, w, h) in new[] { ("WizardImage", 164, 314), ("WizardSmall", 55, 58) })
            foreach (var scale in new[] { 1, 2 })
                Bmp(Render(Path.Combine(installer, name + ".svg"), w * scale, h * scale),
                    Path.Combine(installer, name + (scale == 2 ? "@2x" : "") + ".bmp"));
        Console.WriteLine("brand images written");
    }

    static BitmapSource Render(string file, int width, int height)
    {
        var root = XElement.Load(file);
        var viewBox = root.Attribute("viewBox")!.Value.Split(' ').Select(Num).ToArray();
        var gradients = root.Descendants(Svg + "linearGradient").ToDictionary(g => g.Attribute("id")!.Value, Gradient);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(width / viewBox[2], height / viewBox[3]));
            Draw(dc, root, "#000000", gradients);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    static void Draw(DrawingContext dc, XElement element, string fill, Dictionary<string, Brush> gradients)
    {
        foreach (var e in element.Elements())
        {
            var myFill = (string?)e.Attribute("fill") ?? fill;
            var pushes = 0;
            if (e.Attribute("opacity") is { } opacity) { dc.PushOpacity(Num(opacity.Value)); pushes++; }
            if (e.Attribute("transform") is { } transform) { dc.PushTransform(Transform(transform.Value)); pushes++; }

            if (e.Name == Svg + "g")
                Draw(dc, e, myFill, gradients);
            else if (e.Name == Svg + "rect")
            {
                double A(string n) => e.Attribute(n) is { } a ? Num(a.Value) : 0;
                var rect = new Rect(A("x"), A("y"), A("width"), A("height"));
                var brush = myFill == "none" ? null : myFill.StartsWith("url(#") ? gradients[myFill[5..^1]] : Solid(myFill, 1);
                var pen = e.Attribute("stroke") is { } stroke
                    ? new Pen(Solid(stroke.Value, e.Attribute("stroke-opacity") is { } so ? Num(so.Value) : 1), e.Attribute("stroke-width") is { } sw ? Num(sw.Value) : 1)
                    : null;
                dc.DrawRoundedRectangle(brush, pen, rect, A("rx"), A("rx"));
            }
            for (; pushes > 0; pushes--)
                dc.Pop();
        }
    }

    static Brush Gradient(XElement g)
    {
        double A(string n, double fallback) => g.Attribute(n) is { } a ? Num(a.Value) : fallback;
        var stops = new GradientStopCollection(g.Elements(Svg + "stop").Select(s =>
            new GradientStop((Color)ColorConverter.ConvertFromString(s.Attribute("stop-color")!.Value), Num(s.Attribute("offset")!.Value))));
        return new LinearGradientBrush(stops, new Point(A("x1", 0), A("y1", 0)), new Point(A("x2", 1), A("y2", 0)));
    }

    // "translate(a b) scale(s)" — the only forms the brand files use.
    static Transform Transform(string text)
    {
        var group = new TransformGroup();
        foreach (var part in text.Split(')', StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Trim().Split('(');
            var n = bits[1].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(Num).ToArray();
            group.Children.Insert(0, bits[0] switch
            {
                "translate" => new TranslateTransform(n[0], n.Length > 1 ? n[1] : 0),
                "scale" => new ScaleTransform(n[0], n.Length > 1 ? n[1] : n[0]),
                _ => throw new NotSupportedException(part),
            });
        }
        return group;
    }

    static SolidColorBrush Solid(string hex, double opacity) => new((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };

    static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // Inno Setup wants 24-bit bitmaps without transparency.
    static void Bmp(BitmapSource image, string path)
    {
        var encoder = new BmpBitmapEncoder { Frames = { BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0)) } };
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // ICO with PNG-compressed frames (supported since Windows Vista).
    static void WriteIco(string path, int[] sizes, List<byte[]> images)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            var dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
            writer.Write(dim); writer.Write(dim); writer.Write((byte)0); writer.Write((byte)0);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(images[i].Length); writer.Write(offset);
            offset += images[i].Length;
        }
        images.ForEach(writer.Write);
    }
}
