using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using SkiaSharp;

namespace BuildFinch.Tests;

public class IconTests
{
    [AvaloniaFact]
    public void WindowAndTrayAssetContainsFullColorIconsAtNativeWindowsSizes()
    {
        using var asset = AssetLoader.Open(new Uri("avares://QuantumOps/BuildFinch.ico"));
        using var data = new MemoryStream();
        asset.CopyTo(data);
        data.Position = 0;
        using var reader = new BinaryReader(data);
        Assert.Equal(0, reader.ReadUInt16());
        Assert.Equal(1, reader.ReadUInt16());
        int count = reader.ReadUInt16();
        var sizes = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            data.Position = 6 + 16 * i;
            byte width = reader.ReadByte();
            Assert.Equal(width, reader.ReadByte());
            int size = width == 0 ? 256 : width;
            Assert.True(sizes.Add(size));
            data.Position += 4; // Palette, reserved byte and planes.
            Assert.Equal(32, reader.ReadUInt16());
            int length = reader.ReadInt32();
            data.Position = reader.ReadUInt32();
            using var bitmap = SKBitmap.Decode(reader.ReadBytes(length));
            Assert.NotNull(bitmap);
            Assert.Equal((size, size), (bitmap.Width, bitmap.Height));
            Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
            Assert.Equal(new SKColor(0x05, 0x0C, 0x0D), bitmap.GetPixel(size / 2, size / 8));
            Assert.Contains(new SKColor(0x60, 0xF0, 0xCB), bitmap.Pixels);
            if (size >= 30) Assert.Contains(new SKColor(0, 0xC5, 0xB2), bitmap.Pixels);
        }
        int[] required = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256];
        Assert.Subset(sizes, required.ToHashSet());
    }
}
