// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

namespace SweetPotatoManager.Services;

// Work areas and window bounds are physical pixels. Requested sizes are DIPs.
internal readonly record struct WindowLayout(int X, int Y, int Width, int Height)
{
    internal WindowLayout Center(int width, int height, double scale)
    {
        int w = Math.Clamp((int)Math.Round(width * scale), 1, Math.Max(1, Width - 24));
        int h = Math.Clamp((int)Math.Round(height * scale), 1, Math.Max(1, Height - 24));
        return new(X + (Width - w) / 2, Y + (Height - h) / 2, w, h);
    }

    internal WindowLayout Fit(WindowLayout bounds)
    {
        int w = Math.Min(Width, bounds.Width), h = Math.Min(Height, bounds.Height);
        return new(Math.Clamp(bounds.X, X, X + Width - w), Math.Clamp(bounds.Y, Y, Y + Height - h), w, h);
    }
}
