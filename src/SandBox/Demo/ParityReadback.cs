using SilkEngine;
using SilkEngine.Rendering.BuiltIn;

namespace SandBox;

internal static class ParityReadback
{
    private readonly record struct Sample(
        string Label,
        float NdcX,
        float NdcY,
        byte[] LinearRgb,
        byte[] FinalSrgb
    );

    private static readonly Sample[] Samples =
    [
        new("top-left", -0.5f, 0.45f, [0, 0, 128], [0, 0, 188]),
        new("top-right", 0.5f, 0.45f, [128, 128, 0], [188, 188, 0]),
        new("bottom-left", -0.5f, -0.45f, [128, 0, 0], [188, 0, 0]),
        new("bottom-right", 0.5f, -0.45f, [0, 128, 0], [0, 188, 0]),
        new("back-only", 0.73f, 0.0f, [13, 154, 44], [64, 204, 115]),
    ];

    internal static void Report(string backend, int width, int height, byte[] pixels)
    {
        if (pixels.Length != width * height * 4)
            throw new InvalidDataException(
                $"Readback size {pixels.Length} does not match {width}x{height} RGBA8."
            );
        bool allPass = true;
        foreach (Sample sample in Samples)
        {
            int x = Math.Clamp((int)((sample.NdcX * 0.5f + 0.5f) * width), 0, width - 1);
            int y = Math.Clamp((int)(((0.5f - sample.NdcY * 0.5f) * height)), 0, height - 1);
            int index = (y * width + x) * 4;
            int r = pixels[index];
            int g = pixels[index + 1];
            int b = pixels[index + 2];
            int a = pixels[index + 3];
            bool pass =
                a == 255
                && Math.Abs(r - sample.LinearRgb[0]) <= 2
                && Math.Abs(g - sample.LinearRgb[1]) <= 2
                && Math.Abs(b - sample.LinearRgb[2]) <= 2;
            allPass &= pass;
            int sr = EncodeSrgb(r);
            int sg = EncodeSrgb(g);
            int sb = EncodeSrgb(b);
            bool srgbPass =
                Math.Abs(sr - sample.FinalSrgb[0]) <= 2
                && Math.Abs(sg - sample.FinalSrgb[1]) <= 2
                && Math.Abs(sb - sample.FinalSrgb[2]) <= 2;
            allPass &= srgbPass;
            Log.Info(
                $"Parity readback [{backend}] {sample.Label} pixel=({x},{y}) "
                    + $"linearRT=({r},{g},{b},{a}) expectedRT=({string.Join(',', sample.LinearRgb)}) "
                    + $"sRGB=({sr},{sg},{sb}) expectedSRGB=({string.Join(',', sample.FinalSrgb)}) "
                    + $"{(pass && srgbPass ? "PASS" : "FAIL")}"
            );
        }
        Log.Info($"Parity readback [{backend}] overall: {(allPass ? "PASS" : "FAIL")}");
    }

    internal static void ReportFinalSrgb(string backend, int width, int height, byte[] pixels)
    {
        if (pixels.Length != width * height * 4)
            throw new InvalidDataException(
                $"Window readback size {pixels.Length} does not match {width}x{height} RGBA8."
            );
        bool allPass = true;
        foreach (Sample sample in Samples)
        {
            int x = Math.Clamp((int)((sample.NdcX * 0.5f + 0.5f) * width), 0, width - 1);
            int y = Math.Clamp((int)((0.5f - sample.NdcY * 0.5f) * height), 0, height - 1);
            int index = (y * width + x) * 4;
            int r = pixels[index];
            int g = pixels[index + 1];
            int b = pixels[index + 2];
            bool pass =
                Math.Abs(r - sample.FinalSrgb[0]) <= 2
                && Math.Abs(g - sample.FinalSrgb[1]) <= 2
                && Math.Abs(b - sample.FinalSrgb[2]) <= 2;
            allPass &= pass;
            Log.Info(
                $"Parity final sRGB [{backend}] {sample.Label} pixel=({x},{y}) "
                    + $"window=({r},{g},{b}) expected=({string.Join(',', sample.FinalSrgb)}) "
                    + $"{(pass ? "PASS" : "FAIL")}"
            );
        }
        Log.Info($"Parity final sRGB [{backend}] overall: {(allPass ? "PASS" : "FAIL")}");
    }

    private static int EncodeSrgb(int linearByte)
    {
        double linear = linearByte / 255.0;
        double encoded =
            linear <= 0.0031308
                ? linear * 12.92
                : 1.055 * Math.Pow(linear, 1.0 / 2.4) - 0.055;
        return (int)Math.Round(Math.Clamp(encoded, 0.0, 1.0) * 255.0);
    }
}
