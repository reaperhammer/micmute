// IconConverter.cs — Multi-resolution ICO generator
// Converts single-size or multi-size .ico files (PNG or BMP/DIB backed)
// into multi-resolution .ico files containing 16x16, 24x24, 32x32, 48x48,
// 64x64, and 256x256 entries.
//
// Uses progressive multi-pass downscaling (halving) for small sizes
// to produce sharp icons instead of blurry single-step resizes.
//
// Small sizes (<=64) are stored as 32-bit ARGB BMP/DIB entries with proper
// 1-bit transparency AND masks for maximum compatibility with Windows
// Explorer, taskbar, system tray, and csc.exe /win32icon.
// The 256x256 entry is stored as PNG per the ICO specification.
//
// Usage:
//   IconConverter.exe <icon1.ico> [icon2.ico] [icon3.ico] ...
//
// Each file is converted in-place. Back up your originals if needed.
//
// Build:
//   csc.exe /out:IconConverter.exe /optimize+ /warn:4 /nologo IconConverter.cs

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class IconConverter
{
    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("IconConverter - Multi-resolution ICO generator");
            Console.WriteLine();
            Console.WriteLine("Usage: IconConverter.exe <icon1.ico> [icon2.ico] ...");
            Console.WriteLine();
            Console.WriteLine("Converts .ico files into multi-resolution .ico files");
            Console.WriteLine("containing 16, 24, 32, 48, 64, and 256 pixel entries.");
            Console.WriteLine("Files are converted in-place.");
            return 1;
        }

        int errors = 0;
        foreach (string arg in args)
        {
            if (!ConvertIcon(arg))
                errors++;
        }

        Console.WriteLine();
        Console.WriteLine(errors == 0 ? "Done!" : "Finished with " + errors + " error(s).");
        return errors;
    }

    static bool ConvertIcon(string path)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine("  ERROR: Not found: " + path);
            return false;
        }

        if (!path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("  ERROR: Not an .ico file: " + path);
            return false;
        }

        try
        {
            byte[] icoBytes = File.ReadAllBytes(path);

            // Validate ICO header: reserved (2 bytes) + type (2 bytes) + count (2 bytes)
            if (icoBytes.Length < 6 ||
                BitConverter.ToInt16(icoBytes, 0) != 0 ||
                BitConverter.ToInt16(icoBytes, 2) != 1)
            {
                Console.WriteLine("  ERROR: Invalid ICO header: " + path);
                return false;
            }

            int count = BitConverter.ToInt16(icoBytes, 4);
            if (count <= 0 || icoBytes.Length < 6 + count * 16)
            {
                Console.WriteLine("  ERROR: ICO directory is empty or truncated: " + path);
                return false;
            }

            // Pick the largest entry (preferring higher bit depth on ties)
            int bestIdx = -1;
            int bestSize = 0;
            int bestBpp = 0;
            for (int i = 0; i < count; i++)
            {
                int entryOffset = 6 + i * 16;
                int w = icoBytes[entryOffset];
                if (w == 0) w = 256;
                int bpp = BitConverter.ToInt16(icoBytes, entryOffset + 6);
                if (w > bestSize || (w == bestSize && bpp > bestBpp))
                {
                    bestSize = w;
                    bestBpp = bpp;
                    bestIdx = i;
                }
            }

            int bestEntryOffset = 6 + bestIdx * 16;
            int imgDataSize = BitConverter.ToInt32(icoBytes, bestEntryOffset + 8);
            int imgDataOffset = BitConverter.ToInt32(icoBytes, bestEntryOffset + 12);

            if (imgDataOffset < 0 || imgDataSize <= 0 || imgDataOffset + imgDataSize > icoBytes.Length)
            {
                Console.WriteLine("  ERROR: ICO frame offset out of bounds: " + path);
                return false;
            }

            byte[] imgData = new byte[imgDataSize];
            Array.Copy(icoBytes, imgDataOffset, imgData, 0, imgDataSize);

            using (Bitmap srcBitmap = LoadFrameBitmap(path, imgData, bestSize))
            {
                Console.WriteLine("  " + Path.GetFileName(path) + ": source=" + srcBitmap.Width + "x" + srcBitmap.Height);

                int[] sizes = { 16, 24, 32, 48, 64, 256 };
                byte[][] imageData = new byte[sizes.Length][];

                for (int i = 0; i < sizes.Length; i++)
                {
                    int size = sizes[i];
                    Bitmap resized;

                    if (size == srcBitmap.Width && size == srcBitmap.Height)
                    {
                        resized = new Bitmap(srcBitmap);
                    }
                    else if (size <= 48 && srcBitmap.Width > size * 2)
                    {
                        resized = MultiPassResize(srcBitmap, size);
                    }
                    else
                    {
                        resized = SingleResize(srcBitmap, size);
                    }

                    using (resized)
                    {
                        if (size == 256)
                        {
                            using (MemoryStream ms = new MemoryStream())
                            {
                                resized.Save(ms, ImageFormat.Png);
                                imageData[i] = ms.ToArray();
                            }
                        }
                        else
                        {
                            imageData[i] = CreateDibData(resized, size);
                        }
                    }
                }

                // Write multi-resolution ICO file in-place
                using (FileStream fs = File.Create(path))
                using (BinaryWriter bw = new BinaryWriter(fs))
                {
                    bw.Write((short)0);             // Reserved
                    bw.Write((short)1);             // Type: 1 = ICO
                    bw.Write((short)sizes.Length);  // Number of images

                    int dataOff = 6 + sizes.Length * 16;

                    for (int i = 0; i < sizes.Length; i++)
                    {
                        int size = sizes[i];
                        bw.Write((byte)(size >= 256 ? 0 : size));
                        bw.Write((byte)(size >= 256 ? 0 : size));
                        bw.Write((byte)0);          // Color palette
                        bw.Write((byte)0);          // Reserved
                        bw.Write((short)1);         // Color planes
                        bw.Write((short)32);        // Bits per pixel
                        bw.Write(imageData[i].Length);
                        bw.Write(dataOff);
                        dataOff += imageData[i].Length;
                    }

                    for (int i = 0; i < sizes.Length; i++)
                        bw.Write(imageData[i]);
                }
            }

            Console.WriteLine("    -> 6 sizes, " + new FileInfo(path).Length + " bytes");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("  ERROR processing " + path + ": " + ex.Message);
            return false;
        }
    }

    static bool IsPng(byte[] data)
    {
        return data.Length >= 8 &&
               data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
               data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A;
    }

    static Bitmap LoadFrameBitmap(string icoPath, byte[] imgData, int expectedSize)
    {
        if (IsPng(imgData))
        {
            using (MemoryStream ms = new MemoryStream(imgData))
            using (Bitmap tmp = new Bitmap(ms))
            {
                Bitmap clone = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(clone))
                {
                    g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
                }
                return clone;
            }
        }

        // Handle raw ICO DIB (BITMAPINFOHEADER without 14-byte BITMAPFILEHEADER)
        if (imgData.Length >= 40)
        {
            int biSize = BitConverter.ToInt32(imgData, 0);
            int width = BitConverter.ToInt32(imgData, 4);
            int rawHeight = BitConverter.ToInt32(imgData, 8);
            int height = Math.Abs(rawHeight) / 2;
            short bitCount = BitConverter.ToInt16(imgData, 14);
            int compression = BitConverter.ToInt32(imgData, 16);

            if (biSize == 40 && width > 0 && height > 0 && compression == 0 && (bitCount == 32 || bitCount == 24))
            {
                int xorRowStride = ((width * bitCount + 31) / 32) * 4;
                int xorDataSize = xorRowStride * height;
                int andRowStride = ((width + 31) / 32) * 4;
                int andOffset = biSize + xorDataSize;

                if (imgData.Length >= biSize + xorDataSize)
                {
                    Bitmap dib = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                    bool anyNonZeroAlpha = false;

                    if (bitCount == 32)
                    {
                        for (int i = biSize + 3; i < biSize + xorDataSize; i += 4)
                        {
                            if (imgData[i] != 0)
                            {
                                anyNonZeroAlpha = true;
                                break;
                            }
                        }
                    }

                    bool hasAndMask = imgData.Length >= andOffset + andRowStride * height;

                    for (int row = 0; row < height; row++)
                    {
                        int y = (rawHeight > 0) ? (height - 1 - row) : row;
                        int xorRowStart = biSize + row * xorRowStride;
                        int andRowStart = andOffset + row * andRowStride;

                        for (int x = 0; x < width; x++)
                        {
                            int pxOffset = xorRowStart + x * (bitCount / 8);
                            byte b = imgData[pxOffset];
                            byte g = imgData[pxOffset + 1];
                            byte r = imgData[pxOffset + 2];
                            byte a;

                            if (bitCount == 32 && anyNonZeroAlpha)
                            {
                                a = imgData[pxOffset + 3];
                            }
                            else if (hasAndMask)
                            {
                                int maskByte = imgData[andRowStart + (x >> 3)];
                                bool transparent = ((maskByte >> (7 - (x & 7))) & 1) != 0;
                                a = transparent ? (byte)0 : (byte)255;
                            }
                            else
                            {
                                a = 255;
                            }

                            dib.SetPixel(x, y, Color.FromArgb(a, r, g, b));
                        }
                    }

                    return dib;
                }
            }
        }

        // Fallback for paletted (1/4/8bpp) ICO frames
        using (Icon ico = new Icon(icoPath, expectedSize, expectedSize))
        {
            return ico.ToBitmap();
        }
    }

    static Bitmap MultiPassResize(Bitmap src, int targetSize)
    {
        Bitmap current = new Bitmap(src);

        while (current.Width > targetSize * 2)
        {
            int halfW = Math.Max(targetSize, current.Width / 2);
            int halfH = Math.Max(targetSize, current.Height / 2);
            Bitmap half = new Bitmap(halfW, halfH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(half))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(current, 0, 0, halfW, halfH);
            }
            current.Dispose();
            current = half;
        }

        Bitmap result = SingleResize(current, targetSize);
        current.Dispose();
        return result;
    }

    static Bitmap SingleResize(Bitmap src, int size)
    {
        Bitmap result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(result))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, 0, 0, size, size);
        }
        return result;
    }

    /// <summary>
    /// Creates a BMP/DIB byte array for an ICO entry (BITMAPINFOHEADER + 32bpp XOR mask + 1-bit transparency AND mask).
    /// </summary>
    static byte[] CreateDibData(Bitmap bmp, int size)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter bw = new BinaryWriter(ms))
        {
            int andMaskRowSize = ((size + 31) / 32) * 4;
            int andMaskSize = andMaskRowSize * size;
            byte[] andMask = new byte[andMaskSize];

            // BITMAPINFOHEADER (40 bytes)
            bw.Write(40);                                    // biSize
            bw.Write(size);                                  // biWidth
            bw.Write(size * 2);                              // biHeight (doubled: XOR + AND)
            bw.Write((short)1);                              // biPlanes
            bw.Write((short)32);                             // biBitCount
            bw.Write(0);                                     // biCompression = BI_RGB
            bw.Write(size * size * 4 + andMaskSize);         // biSizeImage
            bw.Write(0);                                     // biXPelsPerMeter
            bw.Write(0);                                     // biYPelsPerMeter
            bw.Write(0);                                     // biClrUsed
            bw.Write(0);                                     // biClrImportant

            // XOR mask (bottom-up BGRA) + 1-bit AND mask (bit=1 where transparent)
            for (int row = 0; row < size; row++)
            {
                int y = size - 1 - row;
                int andRowStart = row * andMaskRowSize;

                for (int x = 0; x < size; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    bw.Write(c.B);
                    bw.Write(c.G);
                    bw.Write(c.R);
                    bw.Write(c.A);

                    if (c.A < 128)
                    {
                        andMask[andRowStart + (x >> 3)] |= (byte)(1 << (7 - (x & 7)));
                    }
                }
            }

            bw.Write(andMask);
            return ms.ToArray();
        }
    }
}
