using AutoHuntTrain.Core.Localization;

namespace AutoHuntTrain.Windows;

// A whole number written through a catalog's printf format ("%d s"), for a value shown beside its control instead of
// inside it. The text is rebuilt only when the number or the language changes. Keep it in a mutable field: a copy
// caches into itself.
internal struct ValueText
{
    private SliderFormat format;
    private CachedText text;

    public string For(int value, string printf)
    {
        var numeric = format.For(printf);
        if (text.TryGet(value, out var cached))
        {
            return cached;
        }

        return text.Set(value, value.ToString(numeric, Loc.Culture));
    }
}
