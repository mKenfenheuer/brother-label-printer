using LabelPrinter.Model;
using LabelPrinter.Printing;
using LabelPrinter.Rendering;

namespace LabelPrinter.Tests;

public class RenderingTests
{
    private static readonly LabelRenderer Renderer = new(new FontCatalog(), new IconCatalog());

    public static TheoryData<string, string> MediaAndTemplates()
    {
        var data = new TheoryData<string, string>();
        foreach (var media in LabelMedia.All)
        {
            foreach (var template in Templates.Keys)
            {
                data.Add(media.Id, template);
            }
        }

        return data;
    }

    private static LabelDocument Sample(string mediaId, string template)
    {
        var doc = new LabelDocument { MediaId = mediaId, LengthMm = 100 };
        doc.Fields.Title = "Karnevalskostüme";
        doc.Fields.Number = "12";
        doc.Fields.Contents = "Clown, Pirat, Perücken, Schminke, Hüte";
        doc.Fields.Location = "Keller · Regal 2";
        doc.Fields.Date = "12/2026";
        Templates.Apply(doc, template);
        foreach (var el in doc.Elements.Where(e => e.Kind == ElementKind.Icon))
        {
            el.Icon = "drama";
        }

        return doc;
    }

    [Theory]
    [MemberData(nameof(MediaAndTemplates))]
    public void RendersEveryTemplateOnEveryMedia(string mediaId, string template)
    {
        var doc = Sample(mediaId, template);
        var print = Renderer.RenderForPrint(doc);
        Assert.Equal(doc.Media.PrintableWidthDots, print.Width);
        Assert.Equal(doc.PrintDots.Along, print.Height);
        Assert.True(CountBlack(print) > 50, "label should contain ink");

        // must be accepted by the encoder
        var job = QlRasterEncoder.Encode(print, doc.Media, new PrintJobOptions());
        Assert.Equal(0x1A, job[^1]);

        var outDir = Environment.GetEnvironmentVariable("LABEL_SAMPLES");
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, $"{mediaId}-{template}.png"), LabelRenderer.ToPng(Renderer.Render(doc)));
        }
    }

    [Fact]
    public void ResolvesGermanAndEnglishPlaceholders()
    {
        var doc = Sample("62", "classic");
        Assert.Equal("#12 Karnevalskostüme / Keller · Regal 2", doc.Resolve("#{nummer} {title} / {ort}"));
    }

    [Fact]
    public void AutoFitKeepsTextInsideItsBox()
    {
        var doc = new LabelDocument { MediaId = "62", LengthMm = 100 };
        doc.Elements.Add(Templates.Text("WEIHNACHTSDEKORATION Wäsche Kostüme", 10, 10, 30, 10, 200));
        var image = Renderer.Render(doc);
        var dpm = LabelMedia.DotsPerMm;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image[x, y])
                {
                    Assert.InRange(x, 10 * dpm - 2, 40 * dpm + 2);
                    Assert.InRange(y, 10 * dpm - 6, 20 * dpm + 6);
                }
            }
        }
    }

    [Fact]
    public void DitherProducesOnlyBlackAndWhite()
    {
        var pixels = Enumerable.Range(0, 64).Select(i => (byte)(i * 4)).ToArray();
        LabelRenderer.FloydSteinberg(pixels, 8, 8, 8);
        Assert.All(pixels, p => Assert.True(p is 0 or 255));
        Assert.InRange(pixels.Count(p => p == 0), 20, 44);
    }

    [Fact]
    public void IconSearchFindsGermanWords()
    {
        var icons = new IconCatalog();
        Assert.Contains("utensils", icons.Search("geschirr"));
        Assert.Contains("party-popper", icons.Search("karneval"));
        Assert.Contains("dumbbell", icons.Search("sport"));
        Assert.True(icons.Count > 1000);
    }

    private static int CountBlack(MonoBitmap image)
    {
        var count = 0;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                count += image[x, y] ? 1 : 0;
            }
        }

        return count;
    }
}
