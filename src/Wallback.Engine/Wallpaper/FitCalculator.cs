using System.Drawing;

namespace Wallback.Engine;

/// <summary>How the reel is fitted to the desktop canvas.</summary>
public enum WallpaperFit
{
    /// <summary>Cover the canvas and crop the overflow. No empty bars.</summary>
    Fill,

    /// <summary>Show the whole frame and letterbox the rest.</summary>
    Fit,

    /// <summary>Distort the frame to exactly match the canvas.</summary>
    Stretch,

    /// <summary>Show the frame at its native pixel size, centred.</summary>
    Center
}

public static class FitCalculator
{
    public static Rectangle Compute(Size canvas, Size video, WallpaperFit fit)
    {
        if (canvas.Width <= 0 || canvas.Height <= 0)
        {
            return new Rectangle(0, 0, Math.Max(1, canvas.Width), Math.Max(1, canvas.Height));
        }

        if (video.Width <= 0 || video.Height <= 0)
        {
            return new Rectangle(0, 0, canvas.Width, canvas.Height);
        }

        if (fit == WallpaperFit.Stretch)
        {
            return new Rectangle(0, 0, canvas.Width, canvas.Height);
        }

        double scale;
        if (fit == WallpaperFit.Fill)
        {
            scale = Math.Max((double)canvas.Width / video.Width, (double)canvas.Height / video.Height);
        }
        else if (fit == WallpaperFit.Fit)
        {
            scale = Math.Min((double)canvas.Width / video.Width, (double)canvas.Height / video.Height);
        }
        else
        {
            scale = 1.0;
        }

        var width = Math.Max(1, (int)Math.Round(video.Width * scale));
        var height = Math.Max(1, (int)Math.Round(video.Height * scale));

        return new Rectangle(
            (canvas.Width - width) / 2,
            (canvas.Height - height) / 2,
            width,
            height);
    }
}
