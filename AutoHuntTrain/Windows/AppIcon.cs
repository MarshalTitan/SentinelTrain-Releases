using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using ECommons.DalamudServices;
using System.IO;
using System.Numerics;

namespace AutoHuntTrain.Windows;

internal static class AppIcon
{
    private const string FileName = "Icon.png";

    private static string? path;
    private static bool? exists;
    private static ISharedImmediateTexture? sharedTexture;

    public static void Draw(ImDrawListPtr dl, Vector2 min, Vector2 max, float rounding, float alpha = 1f)
    {
        path ??= Path.Combine(Svc.PluginInterface.AssemblyLocation.DirectoryName ?? string.Empty, "Images", FileName);
        exists ??= File.Exists(path);

        if (exists.Value)
        {
            sharedTexture ??= Svc.Texture.GetFromFile(path);
            if (sharedTexture.TryGetWrap(out var texture, out _) && texture.Width > 0 && texture.Height > 0)
            {
                var box = max - min;
                var fit = MathF.Min(box.X / texture.Width, box.Y / texture.Height);
                var size = new Vector2(texture.Width, texture.Height) * fit;
                var top = min + (box - size) * 0.5f;
                dl.AddImage(texture.Handle, top, top + size, Vector2.Zero, Vector2.One,
                    Paint.Col(new Vector4(1f, 1f, 1f, alpha)));
                return;
            }
        }

        Paint.Gradient(dl, min, max, Styling.AccentGlowSoft, Styling.AccentGlow, rounding);
        TextDraw.IconCentered(FontAwesomeIcon.Crosshairs, (min + max) * 0.5f, Styling.WithAlpha(Styling.TextStrong, alpha));
    }
}
