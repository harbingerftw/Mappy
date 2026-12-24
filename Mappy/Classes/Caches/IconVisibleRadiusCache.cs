using System;
using Dalamud.Interface.Textures;
using KamiLib.Classes;
using Lumina.Data.Files;

namespace Mappy.Classes.Caches;

/// <summary>
/// Fraction (0-1] of an icon texture's half-size that is covered by its mostly-opaque pixels,
/// measured as the radius of the smallest centered circle containing them. "Mostly-opaque" is relative to the
/// icon's own peak alpha, so both hard-edged icons with glow (60421) and soft blobs (60444) measure sensibly.
/// </summary>
public class IconVisibleRadiusCache : Cache<uint, float>
{
    private const float AlphaThresholdFraction = 0.5f;

    protected override float LoadValue(uint iconId)
    {
        try {
            if (!Service.TextureProvider.TryGetIconPath(new GameIconLookup(iconId), out var path)) return 1.0f;
            if (Service.DataManager.GetFile<TexFile>(path) is not { } tex) return 1.0f;

            var width = tex.Header.Width;
            var height = tex.Header.Height;
            var pixels = tex.ImageData;
            var centerX = width / 2.0f;
            var centerY = height / 2.0f;
            var maxDistanceSquared = 0.0f;

            byte maxAlpha = 0;
            for (var i = 3; i < pixels.Length; i += 4) {
                if (pixels[i] > maxAlpha) maxAlpha = pixels[i];
            }

            var threshold = Math.Max(1, maxAlpha * AlphaThresholdFraction);

            for (var y = 0; y < height; y++) {
                for (var x = 0; x < width; x++) {
                    if (pixels[(y * width + x) * 4 + 3] < threshold) continue;

                    var dx = x + 0.5f - centerX;
                    var dy = y + 0.5f - centerY;
                    maxDistanceSquared = MathF.Max(maxDistanceSquared, dx * dx + dy * dy);
                }
            }

            if (maxDistanceSquared is 0.0f) return 1.0f;

            return MathF.Min(1.0f, MathF.Sqrt(maxDistanceSquared) / MathF.Min(centerX, centerY));
        }
        catch (Exception e) {
            Service.Log.Warning(e, $"Failed to measure visible radius of icon {iconId}");
            return 1.0f;
        }
    }
}
