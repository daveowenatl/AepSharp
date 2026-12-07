namespace AepSharp.Footage;

internal enum MediaFormat { Png, Jpeg, Tiff, Targa, Bmp, Gif, Photoshop }

internal sealed record MediaInfo(MediaFormat Format)
{
    public int Width { get; init; }
    public int Height { get; init; }
    public bool HasAlpha { get; init; }
    public int Depth { get; init; }
    public int BitDepth { get; init; } = 8;
    public int LayerCount { get; init; }
    public int ColorMode { get; init; }
    public int PixelChannels { get; init; }
    public double PixelAspect { get; init; } = 1;
    public byte[]? IccProfile { get; init; }
    public double DurationSeconds { get; init; }
    public double FrameRate { get; init; }
}
