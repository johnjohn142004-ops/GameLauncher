using System.Runtime.InteropServices;

namespace GameLauncher;

internal static class ExecutableIcon
{
    internal const int Size = 128;
    private const int DrawImageAndMask = 3;

    internal static byte[]? ReadPixels(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        int result = SHDefExtractIconW(path, 0, 0, out var icon, 0, Size);
        if (icon == 0)
        {
            return null;
        }

        try
        {
            return result == 0 ? RenderPixels(icon) : null;
        }
        finally
        {
            DestroyIcon(icon);
        }
    }

    private static byte[]? RenderPixels(nint icon)
    {
        var dc = CreateCompatibleDC(0);
        if (dc == 0)
        {
            return null;
        }

        var header = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            Width = Size,
            Height = -Size,
            Planes = 1,
            BitCount = 32
        };
        var bitmap = CreateDIBSection(dc, in header, 0, out var buffer, 0, 0);
        try
        {
            if (bitmap == 0 || buffer == 0)
            {
                return null;
            }

            var previous = SelectObject(dc, bitmap);
            if (previous == 0 || previous == -1)
            {
                return null;
            }

            try
            {
                var black = new byte[Size * Size * 4];
                var white = new byte[black.Length];
                Array.Fill(white, (byte)255);
                if (!DrawOver(dc, icon, buffer, black) || !DrawOver(dc, icon, buffer, white))
                {
                    return null;
                }

                // The difference between black and white backgrounds recovers alpha even for legacy icon masks.
                for (int i = 0; i < black.Length; i += 4)
                {
                    int background = Math.Max(white[i] - black[i], Math.Max(white[i + 1] - black[i + 1], white[i + 2] - black[i + 2]));
                    byte alpha = (byte)(255 - Math.Max(0, background));
                    black[i] = Math.Min(black[i], alpha);
                    black[i + 1] = Math.Min(black[i + 1], alpha);
                    black[i + 2] = Math.Min(black[i + 2], alpha);
                    black[i + 3] = alpha;
                }

                return black;
            }
            finally
            {
                SelectObject(dc, previous);
            }
        }
        finally
        {
            if (bitmap != 0)
            {
                DeleteObject(bitmap);
            }

            DeleteDC(dc);
        }
    }

    private static bool DrawOver(nint dc, nint icon, nint buffer, byte[] pixels)
    {
        Marshal.Copy(pixels, 0, buffer, pixels.Length);
        if (!DrawIconEx(dc, 0, 0, icon, Size, Size, 0, 0, DrawImageAndMask) || !GdiFlush())
        {
            return false;
        }

        Marshal.Copy(buffer, pixels, 0, pixels.Length);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIconW(string file, int index, uint flags, out nint largeIcon, nint smallIcon, uint size);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateDIBSection(nint dc, in BitmapInfoHeader info, uint usage, out nint pixels, nint section, uint offset);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint SelectObject(nint dc, nint handle);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);
}
