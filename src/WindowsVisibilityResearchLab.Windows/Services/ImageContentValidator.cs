using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsVisibilityResearchLab.Core.Models;

namespace WindowsVisibilityResearchLab.Windows.Services;

public static class ImageContentValidator
{
    public static BlackImageAnalysis AnalyzePng(byte[] pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0)
        {
            return new BlackImageAnalysis
            {
                IsLikelyBlackOrBlank = true,
                Summary = "Empty PNG buffer."
            };
        }

        using var ms = new MemoryStream(pngBytes);
        var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        int width = frame.PixelWidth;
        int height = frame.PixelHeight;

        var converted = frame.Format == PixelFormats.Bgra32
            ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        int stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);

        return AnalyzeBgraPixels(pixels, width, height);
    }

    public static BlackImageAnalysis AnalyzeBgraPixels(byte[] bgraPixels, int width, int height)
    {
        if (width < 4 || height < 4 || bgraPixels.Length < width * height * 4)
        {
            return new BlackImageAnalysis
            {
                Width = width,
                Height = height,
                IsLikelyBlackOrBlank = true,
                Summary = $"Invalid or undersized dimensions ({width}x{height})."
            };
        }

        long sampled = 0;
        long nearBlack = 0;
        long transparent = 0;
        double sumLum = 0;
        double sumLumSq = 0;

        int stepBytes = Math.Max(4, (bgraPixels.Length / 4 / 8000) * 4);
        for (int i = 0; i + 3 < bgraPixels.Length; i += stepBytes)
        {
            byte b = bgraPixels[i];
            byte g = bgraPixels[i + 1];
            byte r = bgraPixels[i + 2];
            byte a = bgraPixels[i + 3];

            sampled++;
            if (a == 0) transparent++;
            if (r < 10 && g < 10 && b < 10) nearBlack++;

            double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            sumLum += lum;
            sumLumSq += lum * lum;
        }

        double blackRatio = sampled > 0 ? (double)nearBlack / sampled : 1.0;
        double transRatio = sampled > 0 ? (double)transparent / sampled : 0.0;
        double mean = sampled > 0 ? sumLum / sampled : 0.0;
        double variance = sampled > 0 ? Math.Max(0, (sumLumSq / sampled) - (mean * mean)) : 0.0;
        double stdDev = Math.Sqrt(variance);

        bool isBlank = transRatio > 0.99 || (blackRatio > 0.995 && stdDev < 2.0);
        string summary = isBlank
            ? $"Black/blank frame detected (nearBlack={blackRatio:P1}, stdDev={stdDev:F2}, transparent={transRatio:P1})."
            : $"Valid image content ({width}x{height}, nearBlack={blackRatio:P1}, stdDev={stdDev:F1}).";

        return new BlackImageAnalysis
        {
            Width = width,
            Height = height,
            NearBlackRatio = blackRatio,
            TransparentRatio = transRatio,
            LuminanceStdDev = stdDev,
            IsLikelyBlackOrBlank = isBlank,
            Summary = summary
        };
    }

    public static byte[] EncodeBgraToPng(byte[] bgraPixels, int width, int height)
    {
        for (int i = 3; i < bgraPixels.Length; i += 4)
        {
            bgraPixels[i] = 255;
        }

        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgraPixels, width * 4);
        using var ms = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        encoder.Save(ms);
        return ms.ToArray();
    }
}
