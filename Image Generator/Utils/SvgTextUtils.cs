using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Avalonia.Media;
using Image_Generator.ViewModels.Documents;
using SkiaSharp;

namespace Image_Generator.Utils;

/// <summary>
/// Extracts SVG markup from LLM replies, which often arrive wrapped in
/// markdown code fences or with surrounding prose. The full &lt;svg&gt;…
/// &lt;/svg&gt; element in the reply wins; a fenced block containing "&lt;svg"
/// is the fallback; otherwise the whole text is returned as-is.
/// </summary>
public static class SvgTextUtils
{
    public static string ExtractSvg(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return string.Empty;

        var text = reply.Trim();

        // Prefer the full element from <svg to </svg> anywhere in the reply.
        var start = text.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        var end = text.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
        if (start >= 0 && end > start)
            return text.Substring(start, end + "</svg>".Length - start);

        // Fallback: a fenced block that contains "<svg".
        var fenceStart = text.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart >= 0)
        {
            var firstLineEnd = text.IndexOf('\n', fenceStart);
            if (firstLineEnd > 0)
            {
                var fenceEnd = text.IndexOf("```", firstLineEnd, StringComparison.Ordinal);
                if (fenceEnd > firstLineEnd)
                {
                    var inner = text[(firstLineEnd + 1)..fenceEnd].Trim();
                    if (inner.Contains("<svg", StringComparison.OrdinalIgnoreCase))
                        return inner;
                }
            }
        }

        return text;
    }

    /// <summary>
    /// Appends the floating text stack to an SVG document as a vector text
    /// layer: a &lt;g id="text-layer"&gt; group (SVG's closest thing to a
    /// layer) holding one &lt;path&gt; per annotation, baked from glyph
    /// outlines — true vector, no font dependency, and drawn exactly like
    /// the on-screen overlay (outline stroke first, fill on top, via
    /// paint-order). The layer is inserted before &lt;/svg&gt;.
    /// </summary>
    public static string AppendTextLayer(string svg, IReadOnlyList<TextAnnotationViewModel> annotations)
    {
        var layer = BuildTextLayer(annotations);
        if (layer.Length == 0)
            return svg;

        var close = svg.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
        if (close < 0)
            return svg + layer;
        return svg.Insert(close, layer);
    }

    /// <summary>Builds the &lt;g id="text-layer"&gt; group markup.</summary>
    private static string BuildTextLayer(IReadOnlyList<TextAnnotationViewModel> annotations)
    {
        var sb = new StringBuilder();
        foreach (var a in annotations)
        {
            var paths = BuildAnnotationPaths(a);
            if (paths.Length == 0)
                continue;

            sb.Append("  <g id=\"text-layer\">\n");
            foreach (var d in paths)
            {
                var attrs = a.OutlineScale > 0
                    // paint-order draws the stroke BEHIND the fill, matching
                    // the overlay's halo behaviour.
                    ? $" stroke=\"{ToHex(a.OutlineColor)}\" stroke-width=\"{Fmt(a.GetOutlineWidthPx())}\"" +
                      " stroke-linejoin=\"round\" paint-order=\"stroke fill\""
                    : "";
                sb.Append($"    <path d=\"{d}\" fill=\"{ToHex(a.FillColor)}\"{attrs}/>\n");
            }
            sb.Append("  </g>\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Wraps the annotation's text the same way the display lays it out
    /// (greedy word wrap at the annotation width), then converts each line's
    /// glyph outlines to SVG path data via SkiaSharp.
    /// </summary>
    private static string[] BuildAnnotationPaths(TextAnnotationViewModel a)
    {
        if (string.IsNullOrWhiteSpace(a.Text))
            return Array.Empty<string>();

        var typeface = SKTypeface.FromFamilyName(a.FontFamily) ?? SKTypeface.Default;
        using var font = new SKFont(typeface, (float)a.FontSizePx);

        var lineHeight = a.GetLineHeight(1.0);
        var baseline = a.GetBaseline(1.0);

        var paths = new List<string>();
        var y = 0.0;
        // Wrapping is disabled (matching the overlay): each paragraph is one
        // line, newlines create new lines.
        foreach (var line in a.Text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length == 0)
            {
                y += lineHeight;
                continue;
            }

            using var path = font.GetTextPath(line, new SKPoint(0, (float)(y + baseline)));
            paths.Add(path.ToSvgPathData());
            y += lineHeight;
        }
        return paths.ToArray();
    }

    private static string ToHex(Color c) =>
        $"#{c.R:X2}{c.G:X2}{c.B:X2}" + (c.A == 255 ? "" : $"{c.A:X2}");

    private static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
