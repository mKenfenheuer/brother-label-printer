namespace LabelPrinter.Model;

/// <summary>Ready-made layouts for storage box labels. They scale to every label size.</summary>
public static class Templates
{
    public const string DefaultQrText = "#{number} {title}\n{contents}\n{location}";

    public static readonly IReadOnlyList<string> Keys = ["classic", "number", "qr", "text", "compact"];

    public static void Apply(LabelDocument doc, string key)
    {
        doc.Template = key;
        var w = doc.DesignWidthMm;
        var h = doc.DesignHeightMm;
        doc.Elements = key switch
        {
            "number" => BigNumber(w, h),
            "qr" => WithQr(w, h),
            "text" => TextOnly(w, h),
            "compact" => Compact(w, h),
            _ => Classic(w, h),
        };
    }

    /// <summary>Icon left, title and contents right, location and number in a footer.</summary>
    private static List<LabelElement> Classic(double w, double h)
    {
        var m = Margin(w, h);
        var gap = m;
        var footer = h * 0.2;
        var body = h - 2 * m - footer - gap;
        var icon = Math.Min(body, w * 0.3);
        var textX = m + icon + gap;
        var textW = w - textX - m;
        var badgeW = Math.Max(w * 0.22, footer * 2.2);
        var footerY = h - m - footer;

        return
        [
            new() { Kind = ElementKind.Icon, Icon = "package", X = m, Y = m + (body - icon) / 2, W = icon, H = icon, StrokeWidth = 1.75 },
            Text("{title}", textX, m, textW, body * 0.58, 72, bold: true, valign: VAlign.Bottom),
            Text("{contents}", textX, m + body * 0.6, textW, body * 0.4, 18, font: "roboto-condensed", valign: VAlign.Top),
            new() { Kind = ElementKind.Line, X = m, Y = footerY - gap / 2 - 0.3, W = w - 2 * m, H = 0.6, Thickness = 0.4 },
            Text("{location}", m, footerY, w - 3 * m - badgeW, footer, 20, font: "roboto-condensed"),
            Text("#{number}", w - m - badgeW, footerY, badgeW, footer, 40, bold: true, align: HAlign.Center, invert: true, radius: 1),
        ];
    }

    /// <summary>A large inverted number block, readable from across the room.</summary>
    private static List<LabelElement> BigNumber(double w, double h)
    {
        var m = Margin(w, h);
        var block = Math.Min(h - 2 * m, w * 0.36);
        var textX = m + block + m;
        var textW = w - textX - m;
        var inner = h - 2 * m;

        return
        [
            Text("{number}", m, m, block, inner, 300, font: "inter-black", align: HAlign.Center, invert: true, radius: 1.5, wrap: false),
            Text("{title}", textX, m, textW, inner * 0.45, 72, bold: true, valign: VAlign.Bottom),
            Text("{contents}", textX, m + inner * 0.47, textW, inner * 0.35, 18, font: "roboto-condensed", valign: VAlign.Top),
            Text("{location}", textX, m + inner * 0.84, textW, inner * 0.16, 14, font: "roboto-condensed", valign: VAlign.Bottom),
        ];
    }

    /// <summary>Text left, QR code with the contents right (scan to read the full list).</summary>
    private static List<LabelElement> WithQr(double w, double h)
    {
        var m = Margin(w, h);
        var qr = Math.Min(h - 2 * m, w * 0.4);
        var textW = w - 3 * m - qr;
        var inner = h - 2 * m;

        return
        [
            Text("{title}", m, m, textW, inner * 0.42, 72, bold: true, valign: VAlign.Bottom),
            Text("{contents}", m, m + inner * 0.45, textW, inner * 0.35, 18, font: "roboto-condensed", valign: VAlign.Top),
            Text("#{number}  {location}", m, m + inner * 0.82, textW, inner * 0.18, 16, bold: true, font: "roboto-condensed", valign: VAlign.Bottom),
            new() { Kind = ElementKind.Qr, Text = DefaultQrText, X = w - m - qr, Y = (h - qr) / 2, W = qr, H = qr },
        ];
    }

    private static List<LabelElement> TextOnly(double w, double h)
    {
        var m = Margin(w, h);
        var inner = h - 2 * m;

        return
        [
            Text("{title}", m, m, w - 2 * m, inner * 0.62, 120, bold: true, align: HAlign.Center),
            Text("{contents}", m, m + inner * 0.64, w - 2 * m, inner * 0.36, 20, font: "roboto-condensed", align: HAlign.Center, valign: VAlign.Top),
        ];
    }

    /// <summary>For narrow tapes (12–29 mm): title and number on one line.</summary>
    private static List<LabelElement> Compact(double w, double h)
    {
        var m = Math.Min(Margin(w, h), 1.5);
        var badge = Math.Min(w * 0.3, (h - 2 * m) * 2);

        return
        [
            Text("{title}", m, m, w - 3 * m - badge, h - 2 * m, 72, bold: true, wrap: false),
            Text("{number}", w - m - badge, m, badge, h - 2 * m, 72, bold: true, align: HAlign.Center, invert: true, radius: 1, wrap: false),
        ];
    }

    public static LabelElement Text(
        string text, double x, double y, double w, double h, double size,
        bool bold = false, string font = "inter", HAlign align = HAlign.Left, VAlign valign = VAlign.Middle,
        bool invert = false, double radius = 0, bool wrap = true) => new()
        {
            Kind = ElementKind.Text,
            Text = text,
            X = x,
            Y = y,
            W = w,
            H = h,
            FontSize = size,
            Bold = bold,
            Font = font,
            Align = align,
            VAlign = valign,
            Invert = invert,
            Radius = radius,
            Wrap = wrap,
        };

    private static double Margin(double w, double h) => Math.Clamp(Math.Min(w, h) * 0.06, 1, 3);

    /// <summary>A new element of the given kind, centered on the label.</summary>
    public static LabelElement NewElement(ElementKind kind, LabelDocument doc)
    {
        var w = doc.DesignWidthMm;
        var h = doc.DesignHeightMm;
        var size = Math.Min(w, h) * 0.4;
        var element = kind switch
        {
            ElementKind.Text => Text("Text", 0, 0, Math.Min(w * 0.5, 50), Math.Min(h * 0.3, 15), 36),
            ElementKind.Icon => new LabelElement { Kind = kind, Icon = "package", W = size, H = size, StrokeWidth = 1.75 },
            ElementKind.Qr => new LabelElement { Kind = kind, Text = DefaultQrText, W = size, H = size },
            ElementKind.Frame => new LabelElement { Kind = kind, W = w - 2, H = h - 2, Thickness = 0.5, Radius = 2 },
            ElementKind.Line => new LabelElement { Kind = kind, W = w * 0.6, H = 1, Thickness = 0.4 },
            ElementKind.Image => new LabelElement { Kind = kind, W = size, H = size },
            _ => new LabelElement { Kind = kind },
        };
        element.X = Math.Round((w - element.W) / 2, 1);
        element.Y = Math.Round((h - element.H) / 2, 1);
        return element;
    }
}
