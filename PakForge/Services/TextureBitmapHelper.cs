using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PakForge.Views.Models;

namespace PakForge.Services;

public static class TextureBitmapHelper
{
    public static Bitmap? CreateBitmap(TexturePreviewData tex, string channelMode)
    {
        if (channelMode == "RGBA" || tex.RgbaPixels.Length < tex.Width * tex.Height * 4)
        {
            if (tex.PngBytes.Length == 0) return null;
            using var ms = new MemoryStream(tex.PngBytes);
            return new Bitmap(ms);
        }

        var wb = new WriteableBitmap(
            new PixelSize(tex.Width, tex.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);

        using var fb = wb.Lock();
        var src = tex.RgbaPixels;
        int totalPixels = tex.Width * tex.Height;
        var dst = new byte[totalPixels * 4];

        for (int i = 0; i < totalPixels; i++)
        {
            int idx = i * 4;
            byte r = src[idx];
            byte g = src[idx + 1];
            byte b = src[idx + 2];
            byte a = src[idx + 3];

            switch (channelMode)
            {
                case "RGB":
                    dst[idx] = r;
                    dst[idx + 1] = g;
                    dst[idx + 2] = b;
                    dst[idx + 3] = 255;
                    break;
                case "R":
                    dst[idx] = r;
                    dst[idx + 1] = r;
                    dst[idx + 2] = r;
                    dst[idx + 3] = 255;
                    break;
                case "G":
                    dst[idx] = g;
                    dst[idx + 1] = g;
                    dst[idx + 2] = g;
                    dst[idx + 3] = 255;
                    break;
                case "B":
                    dst[idx] = b;
                    dst[idx + 1] = b;
                    dst[idx + 2] = b;
                    dst[idx + 3] = 255;
                    break;
                case "A":
                    dst[idx] = a;
                    dst[idx + 1] = a;
                    dst[idx + 2] = a;
                    dst[idx + 3] = 255;
                    break;
                default:
                    dst[idx] = r;
                    dst[idx + 1] = g;
                    dst[idx + 2] = b;
                    dst[idx + 3] = a;
                    break;
            }
        }

        Marshal.Copy(dst, 0, fb.Address, dst.Length);
        return wb;
    }

    public static Bitmap? CreatePixelDiffBitmap(TexturePreviewData oldTex, TexturePreviewData newTex, out double changedPercent)
    {
        changedPercent = 0;
        int w = Math.Max(oldTex.Width, newTex.Width);
        int h = Math.Max(oldTex.Height, newTex.Height);
        if (w <= 0 || h <= 0) return null;

        var oldPx = oldTex.RgbaPixels;
        var newPx = newTex.RgbaPixels;
        if (oldPx.Length < oldTex.Width * oldTex.Height * 4 || newPx.Length < newTex.Width * newTex.Height * 4)
            return null;

        var dst = new byte[w * h * 4];
        long changedCount = 0;
        long totalPixels = (long)w * h;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int dstIdx = (y * w + x) * 4;
                bool inOld = x < oldTex.Width && y < oldTex.Height;
                bool inNew = x < newTex.Width && y < newTex.Height;

                if (!inOld || !inNew)
                {
                    // Resolution changed region -> bright cyan highlight
                    dst[dstIdx] = 56;
                    dst[dstIdx + 1] = 189;
                    dst[dstIdx + 2] = 248;
                    dst[dstIdx + 3] = 255;
                    changedCount++;
                    continue;
                }

                int oIdx = (y * oldTex.Width + x) * 4;
                int nIdx = (y * newTex.Width + x) * 4;

                int dr = Math.Abs(oldPx[oIdx] - newPx[nIdx]);
                int dg = Math.Abs(oldPx[oIdx + 1] - newPx[nIdx + 1]);
                int db = Math.Abs(oldPx[oIdx + 2] - newPx[nIdx + 2]);
                int da = Math.Abs(oldPx[oIdx + 3] - newPx[nIdx + 3]);
                int maxDiff = Math.Max(Math.Max(dr, dg), Math.Max(db, da));

                if (maxDiff > 2)
                {
                    // Changed pixel -> vivid magenta/pink intensity
                    changedCount++;
                    dst[dstIdx] = 244;
                    dst[dstIdx + 1] = 63;
                    dst[dstIdx + 2] = 158;
                    dst[dstIdx + 3] = 255;
                }
                else
                {
                    // Unchanged pixel -> dimmed grayscale context
                    byte lum = (byte)((newPx[nIdx] * 0.299 + newPx[nIdx + 1] * 0.587 + newPx[nIdx + 2] * 0.114) * 0.28);
                    dst[dstIdx] = lum;
                    dst[dstIdx + 1] = lum;
                    dst[dstIdx + 2] = lum;
                    dst[dstIdx + 3] = 255;
                }
            }
        }

        changedPercent = totalPixels > 0 ? Math.Round(changedCount * 100.0 / totalPixels, 2) : 0;

        var wb = new WriteableBitmap(
            new PixelSize(w, h),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);

        using var fb = wb.Lock();
        Marshal.Copy(dst, 0, fb.Address, dst.Length);
        return wb;
    }
}
